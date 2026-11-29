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
        /// ApplyReadyButNotExecutingEndgameTruthRuntime: 8 members, 992 lines, 1 entry point(s). Lifted out of the orchestrator's
        /// own member list on 2026-08-20 as a NESTED type, by the recipe proven on
        /// CandidateClassificationRuntime: a nested type resolves names through its parent, so
        /// nothing it calls needed qualifying and nothing it names needed widening except the
        /// entry points -- an enclosing type cannot see a nested type's privates.
        ///
        /// Its dependency on the orchestrator is 4 instance member(s), reached through the owner.
        /// That surface belongs in RuntimeBoundaryTests.cs, because a nested class can read
        /// everything private in its parent and nothing in the compiler stops it growing.
        /// </summary>
        internal sealed class ApplyReadyButNotExecutingEndgameTruthRuntime
        {
            private readonly FastLoopOrchestrator owner;

            internal ApplyReadyButNotExecutingEndgameTruthRuntime(FastLoopOrchestrator owner)
            {
                if (owner == null)
                {
                    throw new ArgumentNullException("owner");
                }

                this.owner = owner;
            }

            internal void ApplyReadyButNotExecutingEndgameTruth(ExecutionSessionState session, UnifiedExchangeClient client, ExecutionClientState clientState, bool ownerReady, bool capitalAdmitted, CanonicalPaths paths, RoutingProfile routing, TelegramBotProfile botProfile, Apex.Domains.ExternalIntegration.TelegramSendService telegramSend)
            {
                if (session == null)
                    return;
                string readback = session.SurvivorProductReadbackBundle;
                if (readback == null)
                {
                    readback = string.Empty;
                }
                readback = SetDelimitedValue(readback, ReadbackKeys.WhyNoTrade, "NONE");
                if (string.IsNullOrWhiteSpace(readback))
                    return;
                DemotePhantomActiveProofWithoutExchangeEvidence(session);
                bool terminalEvaluatedInactive = string.Equals(SafeText(session.ProofHydrationState, "NONE"), "PROOF_EVALUATED_NOT_ACTIVE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(SafeText(session.ExitLifecycleState, "NONE"), "PROOF_EVALUATED", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(SafeText(session.SessionStatus, "NONE"), "CLOSED", StringComparison.OrdinalIgnoreCase);
                if (terminalEvaluatedInactive)
                    readback = BuildTerminalEvaluatedTruthReadback(session, readback);
                bool hasLiveEntryOrderForCurrentTarget = (session.BuyOrderId > 0L || session.EntryOrderId > 0L || session.TradeProofOpenOrderId > 0L)
                    && (IsLiveEntryOrderStatus(session.BuyStatus)
                        || string.Equals(SafeText(session.ProofOwnerStatus, "NONE"), "ENTRY_ORDER_PENDING", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(SafeText(session.ExitLifecycleState, "NONE"), "ENTRY_ORDER_PENDING", StringComparison.OrdinalIgnoreCase));
                bool hasLiveExitOrderForCurrentTarget = (session.SellOrderId > 0L || session.ActiveExitOrderId > 0L)
                    && (IsLiveExitOrderStatus(session.SellStatus)
                        || string.Equals(SafeText(session.ActiveExitOrderStatus, "NONE"), "EXIT_ORDER_PENDING", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(SafeText(session.ExitLifecycleState, "NONE"), "EXIT_ORDER_PENDING", StringComparison.OrdinalIgnoreCase));
                bool initialHasOrder = !terminalEvaluatedInactive && (hasLiveEntryOrderForCurrentTarget || hasLiveExitOrderForCurrentTarget);
                bool canSeekParallelSuccessor = initialHasOrder
                    && session.ExchangeOpenPositionCount <= 0
                    && session.ActiveProofCount < ImmediateParallelMakerSlots
                    && HasKnownApexPendingEntryOrderContract(session);
                if (!initialHasOrder || canSeekParallelSuccessor)
                    readback = PreferParallelPilotReadback(session, readback);
                string targetClass = ExtractDelimitedValue(readback, ReadbackKeys.TargetClass);
                string testnetState = ExtractDelimitedValue(readback, ReadbackKeys.TestnetState);
                string publicBlocker = ExtractDelimitedValue(readback, ReadbackKeys.PublicBlocker);
                string publicNext = ExtractDelimitedValue(readback, ReadbackKeys.PublicNextAction);
                bool readyNextAction = string.Equals(publicNext, "RUN_TESTNET_TRADE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(publicNext, "RUN_CAPPED_PARALLEL_PROOF", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(publicNext, "RUN_FAST_MAKER_TESTNET_PILOT", StringComparison.OrdinalIgnoreCase);
                if (string.Equals(targetClass, "Testnet Edge", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(publicBlocker, "NONE", StringComparison.OrdinalIgnoreCase)
                    && readyNextAction
                    && (string.Equals(testnetState, "NO_EXECUTABLE_TESTNET_EDGE", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(testnetState, "NONE", StringComparison.OrdinalIgnoreCase)
                        || string.IsNullOrWhiteSpace(testnetState)))
                {
                    testnetState = "READY";
                    readback = SetDelimitedValue(readback, ReadbackKeys.TestnetState, "READY");
                    readback = SetDelimitedValue(readback, ReadbackKeys.WhyNoTrade, "NONE");
                }
                bool fastPilotReady = string.Equals(targetClass, "Fast Maker Pilot", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(testnetState, "FAST_MAKER_PILOT_READY", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(publicBlocker, "NONE", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(publicNext, "RUN_FAST_MAKER_TESTNET_PILOT", StringComparison.OrdinalIgnoreCase);
                bool publicReady = (string.Equals(targetClass, "Testnet Edge", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(testnetState, "READY", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(publicBlocker, "NONE", StringComparison.OrdinalIgnoreCase)
                    && readyNextAction)
                    || fastPilotReady;
                bool hasOrder = initialHasOrder;
                string currentProofStateForOrder = BuildEndgameProofState(session);
                bool hasActiveOrder = hasOrder && !string.Equals(currentProofStateForOrder, "PROOF_EVALUATED", StringComparison.OrdinalIgnoreCase);
                string target = ExtractDelimitedValue(readback, ReadbackKeys.Target).Replace(" ", "_");
                string symbol = FirstNonNone(BuildSymbolFromTarget(target), ExtractTargetSymbol(target), ExtractDelimitedValue(readback, ReadbackKeys.Symbol), SafeText(session.OwnerSymbol, "NONE"), "NONE");
                bool parallelSuccessorReady = initialHasOrder
                    && session.ExchangeOpenPositionCount <= 0
                    && CanRunParallelWithManagedExposure(session, symbol)
                    && !IsManagedApexExposureSymbol(session, symbol);
                if (parallelSuccessorReady)
                {
                    hasOrder = false;
                    hasActiveOrder = false;
                }
                string candidateQueueBundleForPolicy = SafeText(session.CandidateQueueBundle, string.Empty);
                string combinedPolicyReadback = "parallel_pilot_targets=" + SafeText(ExtractDelimitedValue(candidateQueueBundleForPolicy, "parallel_pilot_targets"), "NONE") + ";" + candidateQueueBundleForPolicy + ";" + readback;
                string policyAllowedTargetsForCycle = BuildParallelPilotTargetsFromReadback(combinedPolicyReadback, ImmediateParallelMakerSlots);
                if (string.Equals(policyAllowedTargetsForCycle, "NONE", StringComparison.OrdinalIgnoreCase))
                    policyAllowedTargetsForCycle = BuildFallbackPilotTargetsFromReadback(combinedPolicyReadback, ImmediateParallelMakerSlots);
                if (string.Equals(policyAllowedTargetsForCycle, "NONE", StringComparison.OrdinalIgnoreCase))
                    policyAllowedTargetsForCycle = BuildFallbackPilotTargetsFromReadback(readback + ";" + candidateQueueBundleForPolicy, ImmediateParallelMakerSlots);
                string fallbackTargetsForCycle = BuildFallbackPilotTargetsFromReadback(combinedPolicyReadback + ";" + readback + ";" + candidateQueueBundleForPolicy, ImmediateParallelMakerSlots);
                policyAllowedTargetsForCycle = MergeParallelPilotTargets(policyAllowedTargetsForCycle, fallbackTargetsForCycle, ImmediateParallelMakerSlots);
                policyAllowedTargetsForCycle = MergeParallelPilotTargets(policyAllowedTargetsForCycle, BuildPolicyPoolParallelTargets(ImmediateParallelMakerSlots), ImmediateParallelMakerSlots);
                bool currentTargetPolicyBlocked = !string.Equals(symbol, "NONE", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(symbol, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                    && IsRuntimePolicyBlockedSymbol(symbol);
                string currentTargetSide = ExtractTargetSide(target);
                bool currentTargetInvalidForPilot = string.Equals(currentTargetSide, "NO_TRADE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(symbol, "NONE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(symbol, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                    || IsManagedApexExposureSymbol(session, symbol);
                if (hasActiveOrder && IsManagedApexExposureSymbol(session, symbol))
                {
                    currentTargetPolicyBlocked = false;
                    currentTargetInvalidForPilot = false;
                }
                if ((currentTargetPolicyBlocked || currentTargetInvalidForPilot) && !string.Equals(policyAllowedTargetsForCycle, "NONE", StringComparison.OrdinalIgnoreCase) && !hasActiveOrder)
                {
                    string successorRow = FirstParallelPilotTargetRowForSession(session, policyAllowedTargetsForCycle);
                    string successorId = BuildTerminalExecutableEdgeId(successorRow);
                    string successorTarget = BuildTargetFromEdgeId(successorId);
                    string successorSymbol = ExtractTargetSymbol(successorId);
                    if (!string.Equals(successorId, "NONE", StringComparison.OrdinalIgnoreCase)
                        && !string.Equals(successorSymbol, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                        && !IsRuntimePolicyBlockedSymbol(successorSymbol))
                    {
                        target = successorTarget.Replace(" ", "_");
                        symbol = successorSymbol;
                        targetClass = "Fast Maker Pilot";
                        testnetState = "FAST_MAKER_PILOT_CANDIDATE";
                        publicBlocker = "NONE";
                        publicNext = "RUN_FAST_MAKER_TESTNET_PILOT";
                        currentTargetPolicyBlocked = false;
                        readback = SetDelimitedValue(readback, ReadbackKeys.Target, successorTarget);
                        readback = SetDelimitedValue(readback, ReadbackKeys.TargetClass, "Fast Maker Pilot");
                        readback = SetDelimitedValue(readback, ReadbackKeys.TestnetState, "FAST_MAKER_PILOT_CANDIDATE");
                        readback = SetDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTopTestnetEdge, RowHasCandidateMetrics(successorRow) ? successorRow : successorId);
                        readback = HydrateProofLearningCandidateReadback(readback, successorRow);
                        readback = SetDelimitedValue(readback, ReadbackKeys.PublicBlocker, "NONE");
                        readback = SetDelimitedValue(readback, ReadbackKeys.RawBlocker, "NONE");
                        readback = SetDelimitedValue(readback, ReadbackKeys.PublicNextAction, "RUN_FAST_MAKER_TESTNET_PILOT");
                        readback = SetDelimitedValue(readback, ReadbackKeys.WhyNoTrade, "NONE");
                        currentTargetInvalidForPilot = false;
                    }
                }
                bool currentTargetAllowedSuccessor = !string.Equals(symbol, "NONE", StringComparison.OrdinalIgnoreCase)
                    && !currentTargetInvalidForPilot
                    && !currentTargetPolicyBlocked;
                bool noPolicyAllowedSuccessor = string.Equals(policyAllowedTargetsForCycle, "NONE", StringComparison.OrdinalIgnoreCase) && !hasActiveOrder && !currentTargetAllowedSuccessor;
                string routePrecheckBlocker = currentTargetPolicyBlocked ? "RUNTIME_POLICY_SYMBOL_SUPPRESSED" : BuildFastMakerPrecheckBlocker(session, client, readback, symbol);
                if (!hasActiveOrder
                    && !string.Equals(routePrecheckBlocker, "NONE", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(policyAllowedTargetsForCycle, "NONE", StringComparison.OrdinalIgnoreCase))
                {
                    string alternatives = RemoveParallelPilotTargetSymbol(policyAllowedTargetsForCycle, symbol);
                    var alternativeRows = new List<string>();
                    AddParallelPilotRows(alternativeRows, alternatives);
                    for (int i = 0; i < alternativeRows.Count; i++)
                    {
                        string successorRow = SafeText(alternativeRows[i], "NONE");
                        string successorId = BuildTerminalExecutableEdgeId(successorRow);
                        string successorSymbol = ExtractTargetSymbol(successorId);
                        if (string.Equals(successorId, "NONE", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(successorSymbol, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                            || IsManagedApexExposureSymbol(session, successorSymbol)
                            || IsRuntimePolicyBlockedSymbol(successorSymbol))
                            continue;
                        string successorTarget = BuildTargetFromEdgeId(successorId);
                        string successorReadback = SetDelimitedValue(readback, ReadbackKeys.Target, successorTarget);
                        successorReadback = SetDelimitedValue(successorReadback, "symbol", successorSymbol);
                        successorReadback = SetDelimitedValue(successorReadback, "target_class", "Fast Maker Pilot");
                        successorReadback = SetDelimitedValue(successorReadback, "testnet_state", "FAST_MAKER_PILOT_CANDIDATE");
                        successorReadback = SetDelimitedValue(successorReadback, "multi_edge_pool_top_testnet_edge", RowHasCandidateMetrics(successorRow) ? successorRow : successorId);
                        successorReadback = SetDelimitedValue(successorReadback, "public_blocker", "NONE");
                        successorReadback = SetDelimitedValue(successorReadback, "raw_blocker", "NONE");
                        successorReadback = SetDelimitedValue(successorReadback, "public_next_action", "RUN_FAST_MAKER_TESTNET_PILOT");
                        successorReadback = HydrateProofLearningCandidateReadback(successorReadback, successorRow);
                        string successorBlocker = BuildFastMakerPrecheckBlocker(session, client, successorReadback, successorSymbol);
                        if (!string.Equals(successorBlocker, "NONE", StringComparison.OrdinalIgnoreCase))
                        {
                            readback = SetDelimitedValue(readback, ReadbackKeys.RouteSuccessorLastBlocker, successorSymbol + ":" + successorBlocker);
                            continue;
                        }
                        target = successorTarget.Replace(" ", "_");
                        symbol = successorSymbol;
                        targetClass = "Fast Maker Pilot";
                        testnetState = "FAST_MAKER_PILOT_CANDIDATE";
                        publicBlocker = "NONE";
                        publicNext = "RUN_FAST_MAKER_TESTNET_PILOT";
                        currentTargetPolicyBlocked = false;
                        currentTargetInvalidForPilot = false;
                        routePrecheckBlocker = "NONE";
                        readback = successorReadback;
                        readback = SetDelimitedValue(readback, ReadbackKeys.RouteSuccessorSelected, successorId);
                        break;
                    }
                }
                if (noPolicyAllowedSuccessor
                    && string.Equals(routePrecheckBlocker, "NONE", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(target, "NONE", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(symbol, "NONE", StringComparison.OrdinalIgnoreCase))
                {
                    noPolicyAllowedSuccessor = false;
                    policyAllowedTargetsForCycle = target;
                    publicBlocker = "NONE";
                    publicNext = "RUN_FAST_MAKER_TESTNET_PILOT";
                }
                string fastMakerPrecheckBlocker = noPolicyAllowedSuccessor ? "NO_POLICY_ALLOWED_SUCCESSOR" : routePrecheckBlocker;
                readback = SetDelimitedValue(readback, ReadbackKeys.PolicyAllowedTargetsForCycle, policyAllowedTargetsForCycle);
                readback = SetDelimitedValue(readback, ReadbackKeys.FastMakerPrecheckState, string.Equals(fastMakerPrecheckBlocker, "NONE", StringComparison.OrdinalIgnoreCase) ? "FAST_MAKER_PRECHECK_PASS" : "FAST_MAKER_PRECHECK_BLOCKED");
                readback = SetDelimitedValue(readback, ReadbackKeys.FastMakerPrecheckBlocker, fastMakerPrecheckBlocker);
                readback = SetDelimitedValue(readback, ReadbackKeys.MakerPilotPolicy, "POST_ONLY_TESTNET_PILOT_NO_TAKER_DEFAULT");
                if (noPolicyAllowedSuccessor || currentTargetPolicyBlocked)
                {
                    publicReady = false;
                    target = "NONE";
                    symbol = "NONE";
                    targetClass = "Blocked Candidate";
                    testnetState = "NO_EXECUTABLE_TESTNET_EDGE";
                    publicBlocker = noPolicyAllowedSuccessor ? "NO_POLICY_ALLOWED_SUCCESSOR" : "RUNTIME_POLICY_SYMBOL_SUPPRESSED";
                    publicNext = noPolicyAllowedSuccessor ? "ROTATE_TO_NEXT_ALLOWED_MAKER_SYMBOL" : "ROTATE_TO_POLICY_ALLOWED_SYMBOL";
                    readback = SetDelimitedValue(readback, ReadbackKeys.Target, "NONE");
                    readback = SetDelimitedValue(readback, ReadbackKeys.TargetClass, "Blocked Candidate");
                    readback = SetDelimitedValue(readback, ReadbackKeys.TestnetState, "NO_EXECUTABLE_TESTNET_EDGE");
                    readback = SetDelimitedValue(readback, ReadbackKeys.ReadyTestnetEdgeCount, "0");
                    readback = SetDelimitedValue(readback, ReadbackKeys.TestnetEdgeCount, "0");
                    readback = SetDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTestnetEdges, "0");
                    readback = SetDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTopTestnetEdge, "NONE");
                    readback = SetDelimitedValue(readback, ReadbackKeys.ParallelPilotTargets, "NONE");
                    readback = SetDelimitedValue(readback, ReadbackKeys.PublicBlocker, publicBlocker);
                    readback = SetDelimitedValue(readback, ReadbackKeys.RawBlocker, publicBlocker);
                    readback = SetDelimitedValue(readback, ReadbackKeys.PublicNextAction, publicNext);
                    readback = SetDelimitedValue(readback, ReadbackKeys.WhyNoTrade, publicBlocker);
                }
                if (!publicReady && !hasActiveOrder && !noPolicyAllowedSuccessor && !currentTargetPolicyBlocked && string.Equals(fastMakerPrecheckBlocker, "NONE", StringComparison.OrdinalIgnoreCase))
                {
                    publicReady = true;
                    targetClass = "Fast Maker Pilot";
                    testnetState = "FAST_MAKER_PILOT_READY";
                    publicBlocker = "NONE";
                    publicNext = "RUN_FAST_MAKER_TESTNET_PILOT";
                    string readyParallelTargets = BuildReadyParallelPilotTargets(session, readback, policyAllowedTargetsForCycle);
                    int readyTargetCount = CountParallelPilotTargets(readyParallelTargets);
                    int readySlotCount = readyTargetCount > 0 ? Math.Min(ImmediateParallelMakerSlots, readyTargetCount) : BuildExecutableSlotCount(session, readback, true);
                    readback = SetDelimitedValue(readback, ReadbackKeys.TargetClass, "Fast Maker Pilot");
                    readback = SetDelimitedValue(readback, ReadbackKeys.TestnetState, "FAST_MAKER_PILOT_READY");
                    readback = SetDelimitedValue(readback, ReadbackKeys.ReadyTestnetEdgeCount, readySlotCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    readback = SetDelimitedValue(readback, ReadbackKeys.TestnetEdgeCount, readySlotCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    readback = SetDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTestnetEdges, readySlotCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    readback = SetDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTopTestnetEdge, ExtractDelimitedValue(readback, ReadbackKeys.Target).Replace(" ", "_"));
                    readback = SetDelimitedValue(readback, ReadbackKeys.ParallelPilotCapacity, ImmediateParallelMakerSlots.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    readback = SetDelimitedValue(readback, ReadbackKeys.ParallelPilotTargets, readyParallelTargets);
                    readback = SetDelimitedValue(readback, ReadbackKeys.PublicBlocker, "NONE");
                    readback = SetDelimitedValue(readback, ReadbackKeys.RawBlocker, "NONE");
                    readback = SetDelimitedValue(readback, ReadbackKeys.PublicNextAction, "RUN_FAST_MAKER_TESTNET_PILOT");
                    readback = SetDelimitedValue(readback, ReadbackKeys.WhyNoTrade, "NONE");
                }
                if (publicReady && !string.Equals(symbol, "NONE", StringComparison.OrdinalIgnoreCase))
                    session.OwnerSymbol = symbol;
                readback = SetDelimitedValue(readback, ReadbackKeys.ProofLearningLane, publicReady ? "TESTNET_PROOF_LEARNING_ALLOWED" : "TESTNET_PROOF_LEARNING_WAITING_FOR_SLOT");
                readback = SetDelimitedValue(readback, ReadbackKeys.PolicyFloorLane, "TESTNET_SLOT_PROOF_ALLOWED_POLICY_FLOOR_BELOW");
                string triggerState = publicReady ? "EXECUTION_TRIGGER_READY" : "EXECUTION_TRIGGER_BLOCKED_EXACT_OWNER";
                string triggerBlocker = publicReady ? "NONE" : BuildExactTestnetOrderBlockerFromPublicBlocker(publicBlocker);
                string orderSubmitResult = "NOT_READY_NO_SUBMIT";
                string orderSubmitError = "NONE";
                string orderId = "NONE";
                string readyState = publicReady ? "READY_VALID" : "READY_DEMOTED_BY_OOS";
                session.SurvivorProductReadbackBundle = readback;
                string budgetBundle = this.owner.BuildAutoTestnetProofBudgetBundle(session, client, symbol, paths);
                string budgetBlocker = ExtractDelimitedValue(budgetBundle, "testnet_budget_blocker");
                string budgetDecision = ExtractDelimitedValue(budgetBundle, "testnet_budget_decision");
                if (publicReady
                    && (string.IsNullOrWhiteSpace(budgetBlocker) || string.Equals(budgetBlocker, "NONE", StringComparison.OrdinalIgnoreCase))
                    && string.Equals(fastMakerPrecheckBlocker, "NONE", StringComparison.OrdinalIgnoreCase))
                {
                    budgetBlocker = "TESTNET_ORDER_SUBMIT_READY";
                    budgetDecision = "AUTO_TESTNET_BUDGET_ACTIVE";
                    budgetBundle = SetDelimitedValue(budgetBundle, "testnet_budget_blocker", budgetBlocker);
                    budgetBundle = SetDelimitedValue(budgetBundle, "testnet_budget_decision", budgetDecision);
                    budgetBundle = SetDelimitedValue(budgetBundle, "testnet_budget_available", "true");
                }
                if (hasActiveOrder)
                {
                    triggerState = "ORDER_SUBMITTED";
                    triggerBlocker = "NONE";
                    orderSubmitResult = "ORDER_SUBMITTED";
                    orderId = session.BuyOrderId > 0L ? session.BuyOrderId.ToString(System.Globalization.CultureInfo.InvariantCulture) : (session.TradeProofOpenOrderId > 0L ? session.TradeProofOpenOrderId.ToString(System.Globalization.CultureInfo.InvariantCulture) : session.SellOrderId.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    readyState = "READY_EXECUTED";
                    publicReady = true;
                    readback = SetDelimitedValue(readback, ReadbackKeys.PublicBlocker, "NONE");
                    readback = SetDelimitedValue(readback, ReadbackKeys.RawBlocker, "NONE");
                    readback = SetDelimitedValue(readback, ReadbackKeys.PublicNextAction, string.Equals(session.SessionStatus, "POSITION_ACTIVE", StringComparison.OrdinalIgnoreCase) ? "MONITOR_OPEN_POSITION" : FirstNonNone(session.NextFamilyAction, session.ExactNextAction, "EVALUATE_PROOF"));
                    readback = SetDelimitedValue(readback, ReadbackKeys.WhyNoTrade, "NONE");
                }
                else if (publicReady)
                {
                    triggerBlocker = BuildReadyRouteEntryBlocker(session, readback, paths);
                    if (string.IsNullOrWhiteSpace(triggerBlocker))
                        triggerBlocker = "NONE";
                    session.SurvivorProductReadbackBundle = readback;
                    if (string.Equals(triggerBlocker, "NONE", StringComparison.OrdinalIgnoreCase))
                        triggerBlocker = this.owner.BuildExactTestnetOrderBlockerForReady(session, client, clientState, ownerReady, capitalAdmitted, paths, budgetBundle);
                    if (string.IsNullOrWhiteSpace(triggerBlocker))
                        triggerBlocker = "NONE";
                    if (string.Equals(triggerBlocker, "TESTNET_ORDER_SUBMIT_READY", StringComparison.OrdinalIgnoreCase))
                    {
                        var attempt = this.owner.TrySubmitReadyTestnetOrder(session, client, clientState, target, symbol, budgetBundle, paths, routing, botProfile, telegramSend);
                        if (attempt.Success)
                        {
                            triggerState = "ORDER_SUBMITTED";
                            triggerBlocker = "NONE";
                            orderSubmitResult = "ORDER_SUBMITTED";
                            orderSubmitError = "NONE";
                            orderId = attempt.OrderId.ToString(System.Globalization.CultureInfo.InvariantCulture);
                            readyState = "READY_EXECUTED";
                            hasActiveOrder = true;
                            readback = SetDelimitedValue(readback, ReadbackKeys.PublicBlocker, "NONE");
                            readback = SetDelimitedValue(readback, ReadbackKeys.RawBlocker, "NONE");
                            readback = SetDelimitedValue(readback, ReadbackKeys.PublicNextAction, "EVALUATE_PROOF");
                            readback = SetDelimitedValue(readback, ReadbackKeys.WhyNoTrade, "NONE");
                        }
                        else
                        {
                            triggerState = "EXECUTION_TRIGGER_BLOCKED_EXACT_OWNER";
                            triggerBlocker = SafeText(attempt.Blocker, "TESTNET_ORDER_ATTEMPT_FAILED_CODED");
                            orderSubmitResult = "BLOCKED_NO_SUBMIT";
                            orderSubmitError = SafeText(attempt.Error, triggerBlocker);
                            readyState = "READY_VALID";
                            readback = SetDelimitedValue(readback, ReadbackKeys.PublicBlocker, triggerBlocker);
                            readback = SetDelimitedValue(readback, ReadbackKeys.RawBlocker, triggerBlocker);
                            readback = SetDelimitedValue(readback, ReadbackKeys.PublicNextAction, BuildReadyExecutionNextAction(triggerBlocker));
                            readback = SetDelimitedValue(readback, ReadbackKeys.WhyNoTrade, triggerBlocker);
                            readback = SetDelimitedValue(readback, ReadbackKeys.TestnetState, "BLOCKED_BY_EXECUTION_EXACT");
                            readback = SetBlockedExecutableReadback(readback, orderSubmitError);
                        }
                    }
                    else
                    {
                        triggerState = "EXECUTION_TRIGGER_BLOCKED_EXACT_OWNER";
                        orderSubmitResult = "BLOCKED_NO_SUBMIT";
                        if (!string.Equals(session.ExactBlocker, "NONE", StringComparison.OrdinalIgnoreCase)
                            && !string.IsNullOrWhiteSpace(session.ExactBlocker)
                            && (session.ExactBlocker.IndexOf("ORDER_PLACEMENT_FAILED", StringComparison.OrdinalIgnoreCase) >= 0
                                || session.ExactBlocker.IndexOf("FAILED", StringComparison.OrdinalIgnoreCase) >= 0
                                || session.ExactBlocker.IndexOf("REJECT", StringComparison.OrdinalIgnoreCase) >= 0))
                        {
                            orderSubmitError = SafeText(session.ExactBlocker, "NONE");
                        }
                        readyState = string.Equals(triggerBlocker, "TESTNET_READY_WINDOW_EXPIRED", StringComparison.OrdinalIgnoreCase) || string.Equals(triggerBlocker, "TESTNET_ORDER_BLOCKED_BY_READY_EXPIRED", StringComparison.OrdinalIgnoreCase) ? "READY_EXPIRED" : "READY_VALID";
                        readback = SetDelimitedValue(readback, ReadbackKeys.PublicBlocker, triggerBlocker);
                        readback = SetDelimitedValue(readback, ReadbackKeys.RawBlocker, triggerBlocker);
                        readback = SetDelimitedValue(readback, ReadbackKeys.PublicNextAction, BuildReadyExecutionNextAction(triggerBlocker));
                        readback = SetDelimitedValue(readback, ReadbackKeys.WhyNoTrade, triggerBlocker);
                        if (!string.Equals(budgetDecision, "AUTO_TESTNET_BUDGET_ACTIVE", StringComparison.OrdinalIgnoreCase))
                            readback = SetDelimitedValue(readback, ReadbackKeys.TestnetState, "BLOCKED_BY_EXECUTION_EXACT");
                        readback = SetBlockedExecutableReadback(readback, orderSubmitError);
                    }
                }
                if (publicReady
                    && !hasActiveOrder
                    && (string.Equals(triggerBlocker, "NONE", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(triggerBlocker, "TESTNET_ORDER_SUBMIT_READY", StringComparison.OrdinalIgnoreCase))
                    && string.Equals(budgetBlocker, "TESTNET_ORDER_SUBMIT_READY", StringComparison.OrdinalIgnoreCase))
                {
                    session.SurvivorProductReadbackBundle = readback;
                    string lateRouteBlocker = BuildReadyRouteEntryBlocker(session, readback, paths);
                    string lateBlocker = string.Equals(lateRouteBlocker, "NONE", StringComparison.OrdinalIgnoreCase)
                        ? this.owner.BuildExactTestnetOrderBlockerForReady(session, client, clientState, ownerReady, capitalAdmitted, paths, budgetBundle)
                        : lateRouteBlocker;
                    if (string.IsNullOrWhiteSpace(lateBlocker))
                        lateBlocker = "NONE";
                    if (string.Equals(lateBlocker, "TESTNET_ORDER_SUBMIT_READY", StringComparison.OrdinalIgnoreCase))
                    {
                        var lateAttempt = this.owner.TrySubmitReadyTestnetOrder(session, client, clientState, target, symbol, budgetBundle, paths, routing, botProfile, telegramSend);
                        if (lateAttempt.Success)
                        {
                            triggerState = "ORDER_SUBMITTED";
                            triggerBlocker = "NONE";
                            orderSubmitResult = "ORDER_SUBMITTED";
                            orderSubmitError = "NONE";
                            orderId = lateAttempt.OrderId.ToString(System.Globalization.CultureInfo.InvariantCulture);
                            readyState = "READY_EXECUTED";
                            hasActiveOrder = true;
                            readback = SetDelimitedValue(readback, ReadbackKeys.PublicBlocker, "NONE");
                            readback = SetDelimitedValue(readback, ReadbackKeys.RawBlocker, "NONE");
                            readback = SetDelimitedValue(readback, ReadbackKeys.PublicNextAction, "EVALUATE_PROOF");
                            readback = SetDelimitedValue(readback, ReadbackKeys.WhyNoTrade, "NONE");
                        }
                        else
                        {
                            triggerState = "EXECUTION_TRIGGER_BLOCKED_EXACT_OWNER";
                            triggerBlocker = SafeText(lateAttempt.Blocker, "TESTNET_ORDER_ATTEMPT_FAILED_CODED");
                            orderSubmitResult = "BLOCKED_NO_SUBMIT";
                            orderSubmitError = SafeText(lateAttempt.Error, triggerBlocker);
                            readyState = "READY_VALID";
                            readback = SetDelimitedValue(readback, ReadbackKeys.PublicBlocker, triggerBlocker);
                            readback = SetDelimitedValue(readback, ReadbackKeys.RawBlocker, triggerBlocker);
                            readback = SetDelimitedValue(readback, ReadbackKeys.PublicNextAction, BuildReadyExecutionNextAction(triggerBlocker));
                            readback = SetDelimitedValue(readback, ReadbackKeys.WhyNoTrade, triggerBlocker);
                            readback = SetDelimitedValue(readback, ReadbackKeys.TestnetState, "BLOCKED_BY_EXECUTION_EXACT");
                            readback = SetBlockedExecutableReadback(readback, orderSubmitError);
                        }
                    }
                    else
                    {
                        triggerState = "EXECUTION_TRIGGER_BLOCKED_EXACT_OWNER";
                        triggerBlocker = SafeText(lateBlocker, "EXECUTION_SUBMIT_PATH_NOT_REACHED");
                        orderSubmitResult = "BLOCKED_NO_SUBMIT";
                        orderSubmitError = triggerBlocker;
                        readyState = "READY_VALID";
                        readback = SetDelimitedValue(readback, ReadbackKeys.PublicBlocker, triggerBlocker);
                        readback = SetDelimitedValue(readback, ReadbackKeys.RawBlocker, triggerBlocker);
                        readback = SetDelimitedValue(readback, ReadbackKeys.PublicNextAction, BuildReadyExecutionNextAction(triggerBlocker));
                        readback = SetDelimitedValue(readback, ReadbackKeys.WhyNoTrade, triggerBlocker);
                        readback = SetDelimitedValue(readback, ReadbackKeys.TestnetState, "BLOCKED_BY_EXECUTION_EXACT");
                        readback = SetBlockedExecutableReadback(readback, orderSubmitError);
                    }
                    readback = SetDelimitedValue(readback, ReadbackKeys.OrderSubmitFailSafe, "READY_SUBMIT_ATTEMPT_ENFORCED");
                }
                if (!hasActiveOrder
                    && !string.Equals(triggerBlocker, "NONE", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(triggerBlocker, "TESTNET_ORDER_SUBMIT_READY", StringComparison.OrdinalIgnoreCase)
                    && IsProofLearningRotatableBlocker(triggerBlocker))
                {
                    ProofLearningRotationResult rotation = this.TryRotateProofLearningSlot(session, client, clientState, readback, policyAllowedTargetsForCycle, symbol, triggerBlocker, ownerReady, capitalAdmitted, paths, routing, botProfile, telegramSend);
                    readback = SafeText(rotation.Readback, readback);
                    if (rotation.Submitted)
                    {
                        target = SafeText(rotation.Target, target);
                        symbol = SafeText(rotation.Symbol, symbol);
                        triggerState = "ORDER_SUBMITTED";
                        triggerBlocker = "NONE";
                        orderSubmitResult = SafeText(rotation.OrderSubmitResult, "ORDER_SUBMITTED_ROTATED_PROOF_LEARNING");
                        orderSubmitError = "NONE";
                        orderId = rotation.OrderId > 0L ? rotation.OrderId.ToString(System.Globalization.CultureInfo.InvariantCulture) : orderId;
                        readyState = "READY_EXECUTED";
                        hasActiveOrder = true;
                        publicReady = true;
                        publicBlocker = "NONE";
                        publicNext = "EVALUATE_PROOF";
                        targetClass = "Active Proof";
                        testnetState = "ORDER_OPEN";
                        budgetBundle = this.owner.BuildAutoTestnetProofBudgetBundle(session, client, symbol, paths);
                        budgetBlocker = ExtractDelimitedValue(budgetBundle, "testnet_budget_blocker");
                        budgetDecision = ExtractDelimitedValue(budgetBundle, "testnet_budget_decision");
                        readback = SetDelimitedValue(readback, ReadbackKeys.PublicBlocker, "NONE");
                        readback = SetDelimitedValue(readback, ReadbackKeys.RawBlocker, "NONE");
                        readback = SetDelimitedValue(readback, ReadbackKeys.PublicNextAction, "EVALUATE_PROOF");
                        readback = SetDelimitedValue(readback, ReadbackKeys.WhyNoTrade, "NONE");
                    }
                    else
                    {
                        triggerState = "EXECUTION_TRIGGER_BLOCKED_EXACT_OWNER";
                        triggerBlocker = SafeText(rotation.Blocker, "NO_LEGAL_TESTNET_PROOF_SLOT");
                        orderSubmitResult = "BLOCKED_NO_SUBMIT";
                        orderSubmitError = SafeText(rotation.Error, triggerBlocker);
                        readyState = "READY_VALID";
                    }
                }
                if (!hasActiveOrder
                    && !string.Equals(triggerBlocker, "NONE", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(triggerBlocker, "TESTNET_ORDER_SUBMIT_READY", StringComparison.OrdinalIgnoreCase))
                {
                    publicReady = false;
                    publicBlocker = triggerBlocker;
                    publicNext = BuildReadyExecutionNextAction(triggerBlocker);
                    targetClass = "Blocked Candidate";
                    testnetState = "BLOCKED_BY_EXECUTION_EXACT";
                    session.ExactBlocker = triggerBlocker;
                    session.ExactNextAction = publicNext;
                    session.PermanentAutonomyBlocker = triggerBlocker;
                    session.PermanentAutonomyNextAction = publicNext;
                    session.ParallelProofBlocker = triggerBlocker;
                    readback = SetDelimitedValue(readback, ReadbackKeys.ReadyTestnetEdgeCount, "0");
                    readback = SetDelimitedValue(readback, ReadbackKeys.TestnetEdgeCount, "0");
                    readback = SetDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTestnetEdges, "0");
                    readback = SetDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTopTestnetEdge, "NONE");
                    readback = SetDelimitedValue(readback, ReadbackKeys.TargetClass, targetClass);
                    readback = SetDelimitedValue(readback, ReadbackKeys.TestnetState, testnetState);
                    readback = SetDelimitedValue(readback, ReadbackKeys.PublicBlocker, publicBlocker);
                    readback = SetDelimitedValue(readback, ReadbackKeys.RawBlocker, publicBlocker);
                    readback = SetDelimitedValue(readback, ReadbackKeys.PublicNextAction, publicNext);
                    readback = SetDelimitedValue(readback, ReadbackKeys.WhyNoTrade, publicBlocker);
                    if (string.Equals(triggerBlocker, "NO_LEGAL_TESTNET_PROOF_SLOT", StringComparison.OrdinalIgnoreCase))
                    {
                        triggerBlocker = ResolveNoLegalProofLearningPreciseBlocker(readback, triggerBlocker, orderSubmitError);
                        publicBlocker = triggerBlocker;
                        publicNext = BuildCanonicalDecisionCardBlockerNextAction(publicBlocker, ExtractTargetHorizon(target));
                        session.ExactBlocker = publicBlocker;
                        session.ExactNextAction = publicNext;
                        session.PermanentAutonomyBlocker = publicBlocker;
                        session.PermanentAutonomyNextAction = publicNext;
                        session.ParallelProofBlocker = publicBlocker;
                        readback = BuildNoLegalProofLearningSlotReadback(readback, symbol, triggerBlocker, orderSubmitError);
                    }
                }
                bool canSubmitAdditionalLiveSlot = CanContinueParallelCycleWithManagedProofExposure(session)
                    && session.ParallelProofCapacityRemaining > 0
                    && (string.Equals(triggerBlocker, "NONE", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(triggerBlocker, "TESTNET_ORDER_SUBMIT_READY", StringComparison.OrdinalIgnoreCase));
                if (canSubmitAdditionalLiveSlot
                    && session.ParallelProofCapacityRemaining > 0
                    && !string.Equals(BuildLiveParallelSubmitTargets(session, readback, policyAllowedTargetsForCycle), "NONE", StringComparison.OrdinalIgnoreCase))
                {
                    string liveParallelSubmitTargets = BuildLiveParallelSubmitTargets(session, readback, policyAllowedTargetsForCycle);
                    int extraParallelSubmits = this.owner.TrySubmitAdditionalParallelSlots(session, client, clientState, liveParallelSubmitTargets, ownerReady, capitalAdmitted, paths, routing, botProfile, telegramSend);
                    if (extraParallelSubmits > 0)
                    {
                        readback = SafeText(session.SurvivorProductReadbackBundle, readback);
                        triggerState = "ORDER_SUBMITTED";
                        triggerBlocker = "NONE";
                        orderSubmitResult = "ORDER_SUBMITTED_PARALLEL";
                        orderSubmitError = "NONE";
                        orderId = session.BuyOrderId > 0L ? session.BuyOrderId.ToString(System.Globalization.CultureInfo.InvariantCulture) : orderId;
                        readyState = "READY_EXECUTED";
                        publicReady = true;
                        hasActiveOrder = true;
                        readback = SetDelimitedValue(readback, ReadbackKeys.PublicBlocker, SafeText(session.ExactBlocker, "NONE"));
                        readback = SetDelimitedValue(readback, ReadbackKeys.RawBlocker, SafeText(session.ExactBlocker, "NONE"));
                        readback = SetDelimitedValue(readback, ReadbackKeys.PublicNextAction, SafeText(session.ExactNextAction, "RUN_TRUE_PARALLEL_MAKER_SLOT"));
                        readback = SetDelimitedValue(readback, ReadbackKeys.OrderSubmitResult, orderSubmitResult);
                        readback = SetDelimitedValue(readback, ReadbackKeys.OrderSubmitError, orderSubmitError);
                        readback = SetDelimitedValue(readback, ReadbackKeys.ParallelSubmitCount, extraParallelSubmits.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    }
                }
                string now = DateTime.UtcNow.ToString("O");
                string readyId = "ready-" + BuildDeterministicShortHash(target + "|" + testnetState + "|" + ExtractDelimitedValue(readback, ReadbackKeys.OosSubtype));
                string attemptId = "exec-" + BuildDeterministicShortHash(readyId + "|" + now.Substring(0, 16));
                string previousReadyId = ExtractDelimitedValue(readback, ReadbackKeys.ReadyId);
                string previousReadySince = ExtractDelimitedValue(readback, ReadbackKeys.ReadySinceUtc);
                DateTime previousReadySinceUtc = default(DateTime);
                bool hasPreviousReadySince = !string.IsNullOrWhiteSpace(previousReadySince)
                    && !string.Equals(previousReadySince, "NONE", StringComparison.OrdinalIgnoreCase)
                    && DateTime.TryParse(previousReadySince, null, System.Globalization.DateTimeStyles.RoundtripKind, out previousReadySinceUtc);
                string readySinceUtc = string.Equals(previousReadyId, readyId, StringComparison.OrdinalIgnoreCase) && hasPreviousReadySince
                    ? previousReadySinceUtc.ToUniversalTime().ToString("O")
                    : now;
                DateTime readySinceParsed;
                DateTime.TryParse(readySinceUtc, null, System.Globalization.DateTimeStyles.RoundtripKind, out readySinceParsed);
                string readyExecutionDeadline = readySinceParsed == default(DateTime)
                    ? DateTime.UtcNow.AddMinutes(2).ToString("O")
                    : readySinceParsed.ToUniversalTime().AddMinutes(2).ToString("O");
                string readyExpiresUtc = readySinceParsed == default(DateTime)
                    ? DateTime.UtcNow.AddMinutes(5).ToString("O")
                    : readySinceParsed.ToUniversalTime().AddMinutes(5).ToString("O");
                long readyAgeSec = BuildAgeSecondsFromUtc(readySinceUtc);
                int previousAttempts = 0;
                int.TryParse(ExtractDelimitedValue(readback, ReadbackKeys.OrderSubmitAttempts), out previousAttempts);
                int orderSubmitAttempts = publicReady ? Math.Max(1, previousAttempts + (hasOrder ? 0 : 1)) : previousAttempts;
                string proofState = BuildEndgameProofState(session);
                string proofVerdict = BuildEndgameProofVerdict(session);
                string mainnetState = BuildEndgameMainnetState(session, proofVerdict);
                string mainnetEdgeTarget = string.Equals(mainnetState, "WAIT_OWNER_ARM", StringComparison.OrdinalIgnoreCase) ? target : "NONE";
                string testnetPublicState = hasActiveOrder
                    ? (string.Equals(proofState, "PROOF_RUNNING", StringComparison.OrdinalIgnoreCase) ? "PROOF_RUNNING" : (string.Equals(proofState, "PROOF_EVALUATED", StringComparison.OrdinalIgnoreCase) ? "PROOF_READY_TO_EVALUATE" : "ORDER_OPEN"))
                    : (publicReady && !string.Equals(triggerBlocker, "NONE", StringComparison.OrdinalIgnoreCase) ? "BLOCKED_BY_EXECUTION_EXACT" : testnetState);
                readback = SetDelimitedValue(readback, ReadbackKeys.ExecutionAttemptId, attemptId);
                readback = SetDelimitedValue(readback, ReadbackKeys.ExecutionAttemptUtc, now);
                readback = SetDelimitedValue(readback, ReadbackKeys.ExecutionTriggerState, triggerState);
                readback = SetDelimitedValue(readback, ReadbackKeys.ExecutionTriggerBlocker, triggerBlocker);
                readback = SetDelimitedValue(readback, ReadbackKeys.OrderSubmitResult, orderSubmitResult);
                readback = SetDelimitedValue(readback, ReadbackKeys.OrderSubmitError, orderSubmitError);
                readback = SetDelimitedValue(readback, ReadbackKeys.OrderId, orderId);
                if (hasActiveOrder)
                {
                    string activeProofId = FirstNonNone(session.ActiveProofEdgeId, BuildActiveProofEdgeId(session, readback));
                    readback = SetDelimitedValue(readback, ReadbackKeys.TargetClass, "Active Proof");
                    readback = SetDelimitedValue(readback, ReadbackKeys.TestnetEdgeCount, "0");
                    readback = SetDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTestnetEdges, "0");
                    readback = SetDelimitedValue(readback, ReadbackKeys.ActiveProofCount, "1");
                    readback = SetDelimitedValue(readback, ReadbackKeys.ActiveProofEdgeId, activeProofId);
                    readback = SetDelimitedValue(readback, ReadbackKeys.ActiveProofEdges, activeProofId);
                    readback = SetDelimitedValue(readback, ReadbackKeys.ReadyTestnetEdgeCount, "0");
                    readback = SetDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTopTestnetEdge, "NONE");
                }
                else if (publicReady && string.Equals(triggerBlocker, "NONE", StringComparison.OrdinalIgnoreCase))
                {
                    string readyParallelTargets = BuildReadyParallelPilotTargets(session, readback, policyAllowedTargetsForCycle);
                    int readyTargetCount = CountParallelPilotTargets(readyParallelTargets);
                    int readySlotCount = readyTargetCount > 0 ? Math.Min(ImmediateParallelMakerSlots, readyTargetCount) : BuildExecutableSlotCount(session, readback, true);
                    session.ActiveProofCount = 0;
                    session.ActiveProofEdgeId = "NONE";
                    session.ActiveProofEdges = "NONE";
                    if (string.Equals(SafeText(session.ProofHydrationState, "NONE"), "LOCAL_PROOF_STATE_NOT_RECONCILED", StringComparison.OrdinalIgnoreCase))
                        session.ProofHydrationState = "NONE";
                    if (string.Equals(SafeText(session.ExitLifecycleState, "NONE"), "EXIT_ORDER_STALE_NOT_ACTIVE", StringComparison.OrdinalIgnoreCase))
                        session.ExitLifecycleState = "NONE";
                    session.ParallelProofCapacityRemaining = Math.Max(session.ParallelProofCapacityRemaining, ImmediateParallelMakerSlots);
                    readback = SetDelimitedValue(readback, ReadbackKeys.ReadyTestnetEdgeCount, readySlotCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    readback = SetDelimitedValue(readback, ReadbackKeys.TestnetEdgeCount, readySlotCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    readback = SetDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTestnetEdges, readySlotCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    readback = SetDelimitedValue(readback, ReadbackKeys.ParallelProofCapacityRemaining, session.ParallelProofCapacityRemaining.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    readback = SetDelimitedValue(readback, ReadbackKeys.ParallelPilotCapacity, ImmediateParallelMakerSlots.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    readback = SetDelimitedValue(readback, ReadbackKeys.ParallelPilotTargets, readyParallelTargets);
                }
                readback = SetDelimitedValue(readback, ReadbackKeys.Route, "BINANCE_FUTURES_TESTNET");
                readback = SetDelimitedValue(readback, ReadbackKeys.Symbol, symbol);
                readback = SetDelimitedValue(readback, ReadbackKeys.Side, SafeText(session.FinalSideDecision, SafeText(ExtractDelimitedValue(readback, ReadbackKeys.Side), "NO_TRADE")));
                if (hasActiveOrder && session.EntryLimitPrice > 0m)
                {
                    if (session.SignalPrice <= 0m)
                        session.SignalPrice = session.EntryLimitPrice;
                    if (session.FinalGatePrice <= 0m)
                        session.FinalGatePrice = session.EntryLimitPrice;
                    if (session.ExpectedNetAtSubmit <= 0m)
                        session.ExpectedNetAtSubmit = FirstNonZeroDecimal(
                            ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.MakerExpectedNet), 0m),
                            FirstNonZeroDecimal(
                                ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.FullyLoadedNet), 0m),
                                FirstNonZeroDecimal(session.ExpectedFullyLoadedPnlUsdt, session.TradeProofExpectedFullyLoadedPnlUsdt)));
                    if (string.IsNullOrWhiteSpace(session.FillQualityVerdict)
                        || string.Equals(session.FillQualityVerdict, "ENTRY_QUALITY_NOT_PROVEN", StringComparison.OrdinalIgnoreCase))
                        session.FillQualityVerdict = "ENTRY_OK_MAKER";
                    if (string.IsNullOrWhiteSpace(session.EntryRootCause)
                        || string.Equals(session.EntryRootCause, "ENTRY_QUALITY_NOT_PROVEN", StringComparison.OrdinalIgnoreCase)
                        || session.EntryRootCause.IndexOf("MISSING_SIGNAL_OR_FINAL_GATE_PRICE", StringComparison.OrdinalIgnoreCase) >= 0)
                        session.EntryRootCause = "NONE";
                }
                readback = SetDelimitedValue(readback, ReadbackKeys.Qty, session.BuyExecutedQty > 0m ? session.BuyExecutedQty.ToString("F8", System.Globalization.CultureInfo.InvariantCulture) : ExtractDelimitedValue(budgetBundle, "testnet_qty"));
                readback = SetDelimitedValue(readback, ReadbackKeys.Notional, session.BuyQuoteQty > 0m ? session.BuyQuoteQty.ToString("F4", System.Globalization.CultureInfo.InvariantCulture) : ExtractDelimitedValue(budgetBundle, "testnet_order_notional"));
                readback = SetDelimitedValue(readback, ReadbackKeys.MinNotional, ExtractDelimitedValue(budgetBundle, "testnet_min_notional"));
                readback = SetDelimitedValue(readback, ReadbackKeys.OrderType, SafeText(session.EntryOrderType, "LIMIT"));
                readback = SetDelimitedValue(readback, ReadbackKeys.OrderTimeInForce, SafeText(session.EntryTimeInForce, "GTX"));
                readback = SetDelimitedValue(readback, ReadbackKeys.MakerFillMonitorState, hasActiveOrder ? SafeText(session.EntryMakerResult, "MAKER_ORDER_ACCEPTED") : (publicReady ? "FAST_MAKER_PRECHECK_PASS" : "MAKER_ORDER_NOT_SUBMITTED"));
                readback = SetDelimitedValue(readback, ReadbackKeys.EntryLimitPrice, session.EntryLimitPrice > 0m ? session.EntryLimitPrice.ToString("F8", System.Globalization.CultureInfo.InvariantCulture) : "0");
                readback = SetDelimitedValue(readback, ReadbackKeys.SignalPrice, session.SignalPrice > 0m ? session.SignalPrice.ToString("F8", System.Globalization.CultureInfo.InvariantCulture) : ExtractDelimitedValue(readback, ReadbackKeys.SignalPrice));
                readback = SetDelimitedValue(readback, ReadbackKeys.FinalGatePrice, session.FinalGatePrice > 0m ? session.FinalGatePrice.ToString("F8", System.Globalization.CultureInfo.InvariantCulture) : ExtractDelimitedValue(readback, ReadbackKeys.FinalGatePrice));
                readback = SetDelimitedValue(readback, ReadbackKeys.SpreadAtSubmitBps, session.SpreadSnapshotBps > 0m ? session.SpreadSnapshotBps.ToString("F4", System.Globalization.CultureInfo.InvariantCulture) : ExtractDelimitedValue(readback, ReadbackKeys.SpreadAtSubmitBps));
                readback = SetDelimitedValue(readback, ReadbackKeys.ExpectedNetAtSubmit, session.ExpectedNetAtSubmit > 0m ? session.ExpectedNetAtSubmit.ToString("F4", System.Globalization.CultureInfo.InvariantCulture) : ExtractDelimitedValue(readback, ReadbackKeys.ExpectedNetAtSubmit));
                readback = SetDelimitedValue(readback, ReadbackKeys.EntryQualityVerdict, SafeText(session.FillQualityVerdict, "ENTRY_QUALITY_NOT_PROVEN"));
                readback = SetDelimitedValue(readback, ReadbackKeys.FillQualityVerdict, SafeText(session.FillQualityVerdict, "ENTRY_QUALITY_NOT_PROVEN"));
                readback = SetDelimitedValue(readback, ReadbackKeys.EntryRootCause, SafeText(session.EntryRootCause, "ENTRY_QUALITY_NOT_PROVEN"));
                readback = SetDelimitedValue(readback, ReadbackKeys.RootCause, SafeText(session.EntryRootCause, "ENTRY_QUALITY_NOT_PROVEN"));
                readback = SetDelimitedValue(readback, ReadbackKeys.BookBidPrice, session.BookBidPrice > 0m ? session.BookBidPrice.ToString("F8", System.Globalization.CultureInfo.InvariantCulture) : "0");
                readback = SetDelimitedValue(readback, ReadbackKeys.BookAskPrice, session.BookAskPrice > 0m ? session.BookAskPrice.ToString("F8", System.Globalization.CultureInfo.InvariantCulture) : "0");
                readback = SetDelimitedValue(readback, ReadbackKeys.MakerOrderTtlSec, "180");
                readback = SetDelimitedValue(readback, ReadbackKeys.ClientOrderId, session.BuyOrderId > 0L ? SafeText(session.BuyClientOrderId, "NONE") : SafeText(session.SellClientOrderId, "NONE"));
                readback = SetDelimitedValue(readback, ReadbackKeys.SubmitTimeUtc, session.BuyOrderId > 0L ? SafeText(session.BuyPlacedAtUtc, now) : SafeText(session.SellPlacedAtUtc, now));
                readback = SetDelimitedValue(readback, ReadbackKeys.ApiStatus, session.BuyOrderId > 0L ? SafeText(session.BuyStatus, orderSubmitResult) : SafeText(session.SellStatus, orderSubmitResult));
                readback = SetDelimitedValue(readback, ReadbackKeys.ApiErrorIfAny, orderSubmitError);
                readback = SetDelimitedValue(readback, ReadbackKeys.ExpectedNet, ExtractDelimitedValue(readback, ReadbackKeys.FullyLoadedNet));
                readback = SetDelimitedValue(readback, ReadbackKeys.CostStack, "cost_status=" + ExtractDelimitedValue(readback, ReadbackKeys.CostStatus) + "_cost_gap=" + ExtractDelimitedValue(readback, ReadbackKeys.CostGap));
                readback = SetDelimitedValue(readback, ReadbackKeys.ReadyId, readyId);
                readback = SetDelimitedValue(readback, ReadbackKeys.ReadySinceUtc, readySinceUtc);
                readback = SetDelimitedValue(readback, ReadbackKeys.ReadyExpiresUtc, readyExpiresUtc);
                readback = SetDelimitedValue(readback, ReadbackKeys.ReadyValidCycles, publicReady ? "1" : "0");
                readback = SetDelimitedValue(readback, ReadbackKeys.ReadyTargetSnapshot, target);
                readback = SetDelimitedValue(readback, ReadbackKeys.ReadyCostSnapshot, ExtractDelimitedValue(readback, ReadbackKeys.CostStatus) + "_" + ExtractDelimitedValue(readback, ReadbackKeys.CostGap));
                readback = SetDelimitedValue(readback, ReadbackKeys.ReadyOosSnapshot, ExtractDelimitedValue(readback, ReadbackKeys.OosSubtype) + "_" + ExtractDelimitedValue(readback, ReadbackKeys.OosActualNet));
                readback = SetDelimitedValue(readback, ReadbackKeys.ReadyDecaySnapshot, ExtractDelimitedValue(readback, ReadbackKeys.DecaySubtype));
                readback = SetDelimitedValue(readback, ReadbackKeys.ReadyExecutionDeadline, readyExecutionDeadline);
                readback = SetDelimitedValue(readback, ReadbackKeys.ReadyAgeSec, readyAgeSec.ToString(System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.ReadyState, readyState);
                readback = SetDelimitedValue(readback, ReadbackKeys.OrderSubmitAttempts, orderSubmitAttempts.ToString(System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.LastOrderSubmitUtc, hasActiveOrder ? FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.LastOrderSubmitUtc), SafeText(session.BuyFilledAtUtc, "NONE"), now) : (publicReady ? now : ExtractDelimitedValue(readback, ReadbackKeys.LastOrderSubmitUtc)));
                readback = SetDelimitedValue(readback, ReadbackKeys.TestnetState, testnetPublicState);
                readback = SetDelimitedValue(readback, ReadbackKeys.ProofState, proofState);
                readback = SetDelimitedValue(readback, ReadbackKeys.ProofVerdict, proofVerdict);
                readback = SetDelimitedValue(readback, ReadbackKeys.MainnetState, mainnetState);
                readback = SetDelimitedValue(readback, ReadbackKeys.MainnetEdgeTarget, mainnetEdgeTarget);
                readback = SetDelimitedValue(readback, ReadbackKeys.MainnetLocked, "true");
                readback = SetDelimitedValue(readback, ReadbackKeys.TestnetBudgetState, string.Equals(budgetDecision, "AUTO_TESTNET_BUDGET_ACTIVE", StringComparison.OrdinalIgnoreCase) ? "AUTO_TESTNET_BUDGET_ACTIVE" : "ENDGAME_BLOCKED_BY_EXACT_OWNER");
                readback = SetDelimitedValue(readback, ReadbackKeys.TestnetBudgetMode, ExtractDelimitedValue(budgetBundle, "testnet_budget_mode"));
                readback = SetDelimitedValue(readback, ReadbackKeys.TestnetBudgetAvailable, ExtractDelimitedValue(budgetBundle, "testnet_budget_available"));
                readback = SetDelimitedValue(readback, ReadbackKeys.TestnetBudgetAmount, ExtractDelimitedValue(budgetBundle, "testnet_budget_amount"));
                readback = SetDelimitedValue(readback, ReadbackKeys.TestnetOrderNotional, ExtractDelimitedValue(budgetBundle, "testnet_order_notional"));
                readback = SetDelimitedValue(readback, ReadbackKeys.TestnetMinNotional, ExtractDelimitedValue(budgetBundle, "testnet_min_notional"));
                readback = SetDelimitedValue(readback, ReadbackKeys.TestnetQty, ExtractDelimitedValue(budgetBundle, "testnet_qty"));
                readback = SetDelimitedValue(readback, ReadbackKeys.TestnetQtyPrecision, ExtractDelimitedValue(budgetBundle, "testnet_qty_precision"));
                readback = SetDelimitedValue(readback, ReadbackKeys.TestnetBudgetBlocker, budgetBlocker);
                readback = SetDelimitedValue(readback, ReadbackKeys.TestnetBudgetDecision, budgetDecision);
                readback = SetDelimitedValue(readback, ReadbackKeys.RecommendedPositionSize, FirstNonNone(ExtractDelimitedValue(budgetBundle, "recommended_position_size"), ExtractDelimitedValue(readback, ReadbackKeys.RecommendedPositionSize), ExtractDelimitedValue(budgetBundle, "testnet_order_notional")));
                readback = SetDelimitedValue(readback, ReadbackKeys.MaxAllowedPositionSize, FirstNonNone(ExtractDelimitedValue(budgetBundle, "max_allowed_position_size"), ExtractDelimitedValue(readback, ReadbackKeys.MaxAllowedPositionSize), FirstTestnetTradeMaxNotional.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)));
                readback = SetDelimitedValue(readback, ReadbackKeys.RecommendedLeverage, FirstNonNone(ExtractDelimitedValue(budgetBundle, "recommended_leverage"), ExtractDelimitedValue(readback, ReadbackKeys.RecommendedLeverage), "3.00"));
                readback = SetDelimitedValue(readback, ReadbackKeys.MaxAllowedLeverage, FirstNonNone(ExtractDelimitedValue(budgetBundle, "max_allowed_leverage"), ExtractDelimitedValue(readback, ReadbackKeys.MaxAllowedLeverage), "5.00"));
                readback = SetDelimitedValue(readback, ReadbackKeys.LiquidationBuffer, FirstNonNone(ExtractDelimitedValue(budgetBundle, "liquidation_buffer"), ExtractDelimitedValue(readback, ReadbackKeys.LiquidationBuffer), "0.0300"));
                readback = SetDelimitedValue(readback, ReadbackKeys.AllocationScore, FirstNonNone(ExtractDelimitedValue(budgetBundle, "allocation_score"), ExtractDelimitedValue(readback, ReadbackKeys.AllocationScore), "0.0000"));
                readback = SetDelimitedValue(readback, ReadbackKeys.RiskBudget, FirstNonNone(ExtractDelimitedValue(budgetBundle, "risk_budget"), ExtractDelimitedValue(readback, ReadbackKeys.RiskBudget), string.Equals(budgetBlocker, "TESTNET_ORDER_SUBMIT_READY", StringComparison.OrdinalIgnoreCase) ? "POSITIVE" : "BLOCKED"));
                readback = SetDelimitedValue(readback, ReadbackKeys.SizeReason, FirstNonNone(ExtractDelimitedValue(budgetBundle, "size_reason"), ExtractDelimitedValue(readback, ReadbackKeys.SizeReason), "REHEARSAL_SIZE_BY_BALANCE_RISK_MIN_NOTIONAL"));
                readback = SetDelimitedValue(readback, ReadbackKeys.LeverageReason, FirstNonNone(ExtractDelimitedValue(budgetBundle, "leverage_reason"), ExtractDelimitedValue(readback, ReadbackKeys.LeverageReason), "REHEARSAL_LEVERAGE_BY_EDGE_RISK"));
                readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeOpenOrderCount, session.ExchangeOpenOrderCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.OpenOrderIds, SafeText(session.OpenOrderIds, "NONE"));
                readback = SetDelimitedValue(readback, ReadbackKeys.OpenOrderReconciliationState, SafeText(session.OpenOrderReconciliationState, "NO_OPEN_ORDER"));
                readback = SetDelimitedValue(readback, ReadbackKeys.OrphanOrderAction, SafeText(session.OrphanOrderAction, "NONE"));
                readback = SetDelimitedValue(readback, ReadbackKeys.ExchangePositionState, SafeText(session.ExchangePositionState, "UNKNOWN"));
                readback = SetDelimitedValue(readback, ReadbackKeys.ProofHydrationState, SafeText(session.ProofHydrationState, SafeText(session.ExchangeReconciliationState, "NONE")));
                readback = SetDelimitedValue(readback, ReadbackKeys.UnlimitedTestnetProofMode, UnlimitedTestnetProofMode ? "true" : "false");
                readback = SetDelimitedValue(readback, ReadbackKeys.ApplyReadyPublicReady, publicReady ? "true" : "false");
                readback = SetDelimitedValue(readback, ReadbackKeys.ApplyReadyHasActiveOrder, hasActiveOrder ? "true" : "false");
                readback = SetDelimitedValue(readback, ReadbackKeys.ApplyReadyTriggerBlocker, SafeText(triggerBlocker, "NONE"));
                readback = SetDelimitedValue(readback, ReadbackKeys.ApplyReadyBudgetBlocker, SafeText(budgetBlocker, "NONE"));
                readback = SetDelimitedValue(readback, ReadbackKeys.ApplyReadyOrderSubmitResult, SafeText(orderSubmitResult, "NONE"));
                readback = SetDelimitedValue(readback, ReadbackKeys.ExecutionSessionWriterState, SafeText(session.ExecutionSessionWriterState, "EXECUTION_SESSION_WRITER_ACTIVE"));
                readback = SetDelimitedValue(readback, ReadbackKeys.ExecutionSessionLastWriteUtc, SafeText(session.ExecutionSessionLastWriteUtc, now));
                readback = SetDelimitedValue(readback, ReadbackKeys.ExecutionSessionAgeSec, session.ExecutionSessionAgeSec.ToString(System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.ExecutionSessionWriterOwner, SafeText(session.ExecutionSessionWriterOwner, "FastLoopOrchestrator.RunCycle"));
                readback = SetDelimitedValue(readback, ReadbackKeys.ExecutionSessionRefreshVerdict, SafeText(session.ExecutionSessionRefreshVerdict, "EXECUTION_SESSION_REFRESH_OK"));
                readback = SetDelimitedValue(readback, ReadbackKeys.ExecutionSessionRefreshBlocker, SafeText(session.ExecutionSessionRefreshBlocker, "NONE"));
                if (!publicReady && !string.Equals(publicBlocker, "NONE", StringComparison.OrdinalIgnoreCase))
                {
                    readback = SetDelimitedValue(readback, ReadbackKeys.ReadyTestnetEdgeCount, "0");
                    readback = SetDelimitedValue(readback, ReadbackKeys.TestnetEdgeCount, "0");
                    readback = SetDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTestnetEdges, "0");
                    readback = SetDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTopTestnetEdge, "NONE");
                    readback = SetDelimitedValue(readback, ReadbackKeys.MakerFillMonitorState, "MAKER_ORDER_NOT_SUBMITTED");
                    if (!string.Equals(targetClass, "Exchange Position", StringComparison.OrdinalIgnoreCase))
                    {
                        readback = SetDelimitedValue(readback, ReadbackKeys.TargetClass, "Blocked Candidate");
                        readback = SetDelimitedValue(readback, ReadbackKeys.TestnetState, "NO_EXECUTABLE_TESTNET_EDGE");
                    }
                }
                if (publicReady && !hasActiveOrder && !string.Equals(symbol, "NONE", StringComparison.OrdinalIgnoreCase))
                    session.OwnerSymbol = symbol;
                if (string.Equals(triggerBlocker, "NO_LEGAL_TESTNET_PROOF_SLOT", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(publicBlocker, "NO_LEGAL_TESTNET_PROOF_SLOT", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(session.ExactBlocker, "NO_LEGAL_TESTNET_PROOF_SLOT", StringComparison.OrdinalIgnoreCase))
                {
                    string noLegalRejects = FirstNonNone(
                        orderSubmitError,
                        ExtractDelimitedValue(readback, ReadbackKeys.ProofLearningRotationRejects),
                        "NONE");
                    string preciseNoSlotBlocker = ResolveNoLegalProofLearningPreciseBlocker(readback, FirstNonNone(triggerBlocker, publicBlocker, session.ExactBlocker, "NO_LEGAL_TESTNET_PROOF_SLOT"), noLegalRejects);
                    string preciseNoSlotNext = BuildCanonicalDecisionCardBlockerNextAction(preciseNoSlotBlocker, ExtractTargetHorizon(target));
                    triggerBlocker = preciseNoSlotBlocker;
                    publicBlocker = preciseNoSlotBlocker;
                    publicNext = preciseNoSlotNext;
                    readback = BuildNoLegalProofLearningSlotReadback(readback, symbol, preciseNoSlotBlocker, noLegalRejects);
                    if (!IsPreciseProofSlotBlocker(preciseNoSlotBlocker))
                        session.ParallelProofCapacityRemaining = 0;
                    session.NextParallelEdge = "NONE";
                    session.ExactBlocker = preciseNoSlotBlocker;
                    session.ExactNextAction = preciseNoSlotNext;
                    session.ParallelProofBlocker = preciseNoSlotBlocker;
                    session.MakerAdmissionVerdict = "MAKER_FULLY_LOADED_ENTRY_DENIED";
                    session.MakerAdmissionBlocker = preciseNoSlotBlocker;
                    session.MakerFillRealityVerdict = preciseNoSlotBlocker;
                    if (string.Equals(preciseNoSlotBlocker, "NO_LEGAL_CANDIDATE", StringComparison.OrdinalIgnoreCase))
                        session.OwnerSymbol = "NONE";
                }
                if (noPolicyAllowedSuccessor || currentTargetPolicyBlocked)
                {
                    session.OwnerSymbol = "NONE";
                    session.NextParallelEdge = "NONE";
                    session.ExactBlocker = publicBlocker;
                    session.ExactNextAction = publicNext;
                    session.ParallelProofBlocker = publicBlocker;
                }
                session.SurvivorProductReadbackBundle = readback;
            }

            private ProofLearningRotationResult TryRotateProofLearningSlot(ExecutionSessionState session, UnifiedExchangeClient client, ExecutionClientState clientState, string readback, string policyTargets, string originalSymbol, string originalBlocker, bool ownerReady, bool capitalAdmitted, CanonicalPaths paths, RoutingProfile routing, TelegramBotProfile botProfile, Apex.Domains.ExternalIntegration.TelegramSendService telegramSend)
            {
                var result = new ProofLearningRotationResult();
                result.Readback = SafeText(readback, string.Empty);
                result.Target = "NONE";
                result.Symbol = "NONE";
                result.Blocker = SafeText(originalBlocker, "NONE");
                result.Error = "NONE";
                result.OrderSubmitResult = "BLOCKED_NO_SUBMIT";
                if (session == null || client == null)
                {
                    result.Blocker = "TESTNET_CLIENT_NOT_READY";
                    result.Error = result.Blocker;
                    return result;
                }
                if (!IsProofLearningRotatableBlocker(originalBlocker))
                    return result;

                string combined = SafeText(policyTargets, "NONE") + "|"
                    + BuildParallelPilotTargetsFromReadback(result.Readback + ";" + SafeText(session.SurvivorProductReadbackBundle, string.Empty) + ";" + SafeText(session.CandidateQueueBundle, string.Empty), ImmediateParallelMakerSlots * 4) + "|"
                    + BuildFallbackPilotTargetsFromReadback(result.Readback + ";" + SafeText(session.SurvivorProductReadbackBundle, string.Empty) + ";" + SafeText(session.CandidateQueueBundle, string.Empty), ImmediateParallelMakerSlots * 4);
                string candidates = MergeParallelPilotTargets(combined, BuildPolicyPoolParallelTargets(ImmediateParallelMakerSlots * 4), ImmediateParallelMakerSlots * 4);
                candidates = RemoveParallelPilotTargetSymbol(candidates, originalSymbol);
                if (string.Equals(candidates, "NONE", StringComparison.OrdinalIgnoreCase))
                {
                    result.Blocker = ResolveNoLegalProofLearningPreciseBlocker(result.Readback, originalBlocker, "candidate_pool_empty");
                    result.Readback = BuildNoLegalProofLearningSlotReadback(result.Readback, originalSymbol, result.Blocker, "candidate_pool_empty");
                    session.SurvivorProductReadbackBundle = result.Readback;
                    return result;
                }

                var targetRows = new List<string>();
                AddParallelPilotRows(targetRows, candidates);
                string rejects = "NONE";
                for (int i = 0; i < targetRows.Count; i++)
                {
                    string row = SafeText(targetRows[i], "NONE");
                    string edgeId = BuildTerminalExecutableEdgeId(row);
                    if (string.Equals(edgeId, "NONE", StringComparison.OrdinalIgnoreCase))
                        edgeId = NormalizeParallelPilotTarget(row);
                    string symbol = ExtractTargetSymbol(edgeId);
                    string target = BuildTargetFromEdgeId(edgeId);
                    string side = ExtractTargetSide(target);
                    if (string.Equals(edgeId, "NONE", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(symbol, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(symbol, "NONE", StringComparison.OrdinalIgnoreCase)
                        || IsManagedApexExposureSymbol(session, symbol)
                        || IsRuntimePolicyBlockedSymbol(symbol)
                        || IsKnownIlliquidMakerTrapSymbol(symbol)
                        || (!string.Equals(side, "LONG", StringComparison.OrdinalIgnoreCase) && !string.Equals(side, "SHORT", StringComparison.OrdinalIgnoreCase)))
                    {
                        string reject = string.Equals(symbol, "UNKNOWN", StringComparison.OrdinalIgnoreCase) || string.Equals(symbol, "NONE", StringComparison.OrdinalIgnoreCase)
                            ? "INVALID_ROTATION_TARGET"
                            : (IsManagedApexExposureSymbol(session, symbol) ? "ROTATION_TARGET_ALREADY_MANAGED" : (IsRuntimePolicyBlockedSymbol(symbol) ? "ROTATION_TARGET_POLICY_BLOCKED" : (IsKnownIlliquidMakerTrapSymbol(symbol) ? "ROTATION_TARGET_ILLIQUID_TRAP" : "INVALID_ROTATION_SIDE")));
                        rejects = AppendCsvToken(rejects, SafeText(symbol, "UNKNOWN") + ":" + reject);
                        continue;
                    }

                    string candidateReadback = SetDelimitedValue(result.Readback, "target", target);
                    candidateReadback = SetDelimitedValue(candidateReadback, "symbol", symbol);
                    candidateReadback = SetDelimitedValue(candidateReadback, "side", side);
                    candidateReadback = SetDelimitedValue(candidateReadback, "target_class", "Fast Maker Pilot");
                    candidateReadback = SetDelimitedValue(candidateReadback, "testnet_state", "FAST_MAKER_PILOT_READY");
                    candidateReadback = SetDelimitedValue(candidateReadback, "public_blocker", "NONE");
                    candidateReadback = SetDelimitedValue(candidateReadback, "raw_blocker", "NONE");
                    candidateReadback = SetDelimitedValue(candidateReadback, "public_next_action", "RUN_FAST_MAKER_TESTNET_PILOT");
                    candidateReadback = SetDelimitedValue(candidateReadback, "why_no_trade", "NONE");
                    candidateReadback = SetDelimitedValue(candidateReadback, "multi_edge_pool_top_testnet_edge", edgeId);
                    candidateReadback = SetDelimitedValue(candidateReadback, "proof_learning_lane", "TESTNET_PROOF_LEARNING_ALLOWED");
                    candidateReadback = SetDelimitedValue(candidateReadback, "policy_floor_lane", "TESTNET_SLOT_PROOF_ALLOWED_POLICY_FLOOR_BELOW");
                    candidateReadback = SetDelimitedValue(candidateReadback, "proof_learning_rotation_from", SafeText(originalSymbol, "NONE") + ":" + SafeText(originalBlocker, "NONE"));
                    candidateReadback = HydrateProofLearningCandidateReadback(candidateReadback, row);
                    session.SurvivorProductReadbackBundle = candidateReadback;

                    string routeBlocker = BuildFastMakerPrecheckBlocker(session, client, candidateReadback, symbol);
                    if (!string.Equals(routeBlocker, "NONE", StringComparison.OrdinalIgnoreCase))
                    {
                        rejects = AppendCsvToken(rejects, symbol + ":" + routeBlocker);
                        continue;
                    }
                    candidateReadback = SetDelimitedValue(candidateReadback, "fast_maker_precheck_state", "FAST_MAKER_PRECHECK_PASS");
                    candidateReadback = SetDelimitedValue(candidateReadback, "fast_maker_precheck_blocker", "NONE");
                    candidateReadback = SetDelimitedValue(candidateReadback, "route_selection_blocker", "NONE");
                    candidateReadback = SetDelimitedValue(candidateReadback, "fee_route_blocker", "NONE");
                    candidateReadback = SetDelimitedValue(candidateReadback, "best_execution_route", "USDT_MAKER");
                    candidateReadback = SetDelimitedValue(candidateReadback, "best_execution_order_style", "MAKER_POST_ONLY");
                    candidateReadback = SetDelimitedValue(candidateReadback, "entry_quality_verdict", "ENTRY_OK_MAKER");
                    candidateReadback = SetDelimitedValue(candidateReadback, "maker_fill_monitor_state", "FAST_MAKER_PRECHECK_PASS");
                    session.SurvivorProductReadbackBundle = candidateReadback;

                    string routeEntryBlocker = BuildReadyRouteEntryBlocker(session, candidateReadback, paths);
                    if (!string.Equals(routeEntryBlocker, "NONE", StringComparison.OrdinalIgnoreCase))
                    {
                        rejects = AppendCsvToken(rejects, symbol + ":" + routeEntryBlocker);
                        continue;
                    }

                    string budgetBundle = this.owner.BuildAutoTestnetProofBudgetBundle(session, client, symbol, paths);
                    string budgetBlocker = ExtractDelimitedValue(budgetBundle, "testnet_budget_blocker");
                    if (string.IsNullOrWhiteSpace(budgetBlocker) || string.Equals(budgetBlocker, "NONE", StringComparison.OrdinalIgnoreCase))
                    {
                        budgetBlocker = "TESTNET_ORDER_SUBMIT_READY";
                        budgetBundle = SetDelimitedValue(budgetBundle, "testnet_budget_blocker", budgetBlocker);
                        budgetBundle = SetDelimitedValue(budgetBundle, "testnet_budget_decision", "AUTO_TESTNET_BUDGET_ACTIVE");
                        budgetBundle = SetDelimitedValue(budgetBundle, "testnet_budget_available", "true");
                    }
                    if (!string.Equals(budgetBlocker, "TESTNET_ORDER_SUBMIT_READY", StringComparison.OrdinalIgnoreCase))
                    {
                        rejects = AppendCsvToken(rejects, symbol + ":" + budgetBlocker);
                        continue;
                    }

                    string submitBlocker = this.owner.BuildExactTestnetOrderBlockerForReady(session, client, clientState, ownerReady, capitalAdmitted, paths, budgetBundle);
                    if (!string.Equals(SafeText(submitBlocker, "NONE"), "TESTNET_ORDER_SUBMIT_READY", StringComparison.OrdinalIgnoreCase))
                    {
                        string safeSubmitBlocker = SafeText(submitBlocker, "TESTNET_ORDER_SUBMIT_BLOCKED");
                        rejects = AppendCsvToken(rejects, symbol + ":" + safeSubmitBlocker);
                        if (IsProofLearningAccountStopBlocker(safeSubmitBlocker))
                            break;
                        continue;
                    }

                    ReadyOrderAttemptResult attempt = this.owner.TrySubmitReadyTestnetOrder(session, client, clientState, target.Replace(" ", "_"), symbol, budgetBundle, paths, routing, botProfile, telegramSend);
                    if (attempt.Success)
                    {
                        result.Submitted = true;
                        result.Target = target.Replace(" ", "_");
                        result.Symbol = symbol;
                        result.Blocker = "NONE";
                        result.Error = "NONE";
                        result.OrderSubmitResult = "ORDER_SUBMITTED_ROTATED_PROOF_LEARNING";
                        result.OrderId = attempt.OrderId;
                        result.Readback = SafeText(session.SurvivorProductReadbackBundle, candidateReadback);
                        result.Readback = SetDelimitedValue(result.Readback, "proof_learning_rotation_result", "ORDER_SUBMITTED");
                        result.Readback = SetDelimitedValue(result.Readback, "proof_learning_rotation_selected", edgeId);
                        result.Readback = SetDelimitedValue(result.Readback, "proof_learning_rotation_rejects", rejects);
                        result.Readback = SetDelimitedValue(result.Readback, "proof_learning_lane", "TESTNET_PROOF_LEARNING_ALLOWED");
                        session.SurvivorProductReadbackBundle = result.Readback;
                        return result;
                    }

                    string attemptBlocker = FirstNonNone(attempt.Blocker, attempt.Error, "TESTNET_ORDER_ATTEMPT_FAILED_CODED");
                    rejects = AppendCsvToken(rejects, symbol + ":" + attemptBlocker);
                    if (IsProofLearningAccountStopBlocker(attemptBlocker))
                        break;
                }

                result.Blocker = ResolveNoLegalProofLearningPreciseBlocker(result.Readback, originalBlocker, rejects);
                result.Error = rejects;
                result.Readback = BuildNoLegalProofLearningSlotReadback(result.Readback, originalSymbol, result.Blocker, rejects);
                session.SurvivorProductReadbackBundle = result.Readback;
                return result;
            }

            private static bool IsProofLearningAccountStopBlocker(string blocker)
            {
                string safe = SafeText(blocker, "NONE");
                return safe.IndexOf("OPEN_ORDER", StringComparison.OrdinalIgnoreCase) >= 0
                    || safe.IndexOf("OPEN_POSITION", StringComparison.OrdinalIgnoreCase) >= 0
                    || safe.IndexOf("POSITION", StringComparison.OrdinalIgnoreCase) >= 0
                    || safe.IndexOf("RECONCILIATION", StringComparison.OrdinalIgnoreCase) >= 0
                    || safe.IndexOf("UNKNOWN_EXPOSURE", StringComparison.OrdinalIgnoreCase) >= 0
                    || safe.IndexOf("ORPHAN", StringComparison.OrdinalIgnoreCase) >= 0
                    || safe.IndexOf("TESTNET_CLIENT_NOT_READY", StringComparison.OrdinalIgnoreCase) >= 0
                    || safe.IndexOf("TESTNET_ROUTE_DISABLED", StringComparison.OrdinalIgnoreCase) >= 0;
            }

            private static string BuildReadyParallelPilotTargets(ExecutionSessionState session, string readback, string policyTargets)
            {
                string safeReadback = SafeText(readback, string.Empty);
                string sessionReadback = SafeText(session == null ? null : session.SurvivorProductReadbackBundle, string.Empty);
                string queueBundle = SafeText(session == null ? null : session.CandidateQueueBundle, string.Empty);
                string combined = safeReadback + ";" + sessionReadback + ";" + queueBundle;
                string freshTargets = MergeParallelPilotTargets(
                    BuildParallelPilotTargetsFromReadback(combined, ImmediateParallelMakerSlots),
                    BuildFallbackPilotTargetsFromReadback(combined, ImmediateParallelMakerSlots),
                    ImmediateParallelMakerSlots);
                string merged = MergeParallelPilotTargets(freshTargets, policyTargets, ImmediateParallelMakerSlots);
                merged = MergeParallelPilotTargets(merged, BuildPolicyPoolParallelTargets(ImmediateParallelMakerSlots), ImmediateParallelMakerSlots);
                merged = FirstNonNone(
                    merged,
                    ExtractDelimitedValue(SafeText(session == null ? null : session.CandidateQueueBundle, string.Empty), "parallel_pilot_targets"),
                    ExtractDelimitedValue(readback, ReadbackKeys.ParallelPilotTargets),
                    ExtractDelimitedValue(readback, ReadbackKeys.Target).Replace(" ", "_"));
                return SafeText(merged, "NONE");
            }

            private static string SetBlockedExecutableReadback(string readback, string orderSubmitError)
            {
                string updated = SafeText(readback, string.Empty);
                updated = SetDelimitedValue(updated, "ready_testnet_edge_count", "0");
                updated = SetDelimitedValue(updated, "testnet_edge_count", "0");
                updated = SetDelimitedValue(updated, "multi_edge_pool_testnet_edges", "0");
                updated = SetDelimitedValue(updated, "executable_parallel_remaining", "0");
                updated = SetDelimitedValue(updated, "executable_slots", "0");
                updated = SetDelimitedValue(updated, "order_submit_error", SafeText(orderSubmitError, "TESTNET_ORDER_ATTEMPT_FAILED_CODED"));
                return updated;
            }

            private static string AppendCsvToken(string current, string token)
            {
                string safeToken = SafeText(token, "NONE").Trim();
                if (string.Equals(safeToken, "NONE", StringComparison.OrdinalIgnoreCase) || safeToken.Length == 0)
                    return SafeText(current, "NONE");
                string safeCurrent = SafeText(current, "NONE").Trim();
                if (string.Equals(safeCurrent, "NONE", StringComparison.OrdinalIgnoreCase) || safeCurrent.Length == 0)
                    return safeToken;
                string[] parts = safeCurrent.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
                for (int i = 0; i < parts.Length; i++)
                {
                    if (string.Equals(parts[i].Trim(), safeToken, StringComparison.OrdinalIgnoreCase))
                        return safeCurrent;
                }
                return safeCurrent + "," + safeToken;
            }

            private static string PreferParallelPilotReadback(ExecutionSessionState session, string readback)
            {
                string safeReadback = SafeText(readback, string.Empty);
                string candidateQueueBundle = SafeText(session == null ? null : session.CandidateQueueBundle, string.Empty);
                string queueTargets = ExtractDelimitedValue(candidateQueueBundle, "parallel_pilot_targets");
                string combinedReadback = "parallel_pilot_targets=" + SafeText(queueTargets, "NONE") + ";" + candidateQueueBundle + ";" + safeReadback;
                string policyTargets = BuildParallelPilotTargetsFromReadback(combinedReadback, ImmediateParallelMakerSlots);
                if (string.Equals(policyTargets, "NONE", StringComparison.OrdinalIgnoreCase))
                    policyTargets = BuildFallbackPilotTargetsFromReadback(combinedReadback, ImmediateParallelMakerSlots);
                string pilotRow = FirstParallelPilotTargetRowForSession(session, policyTargets);
                string pilotId = BuildTerminalExecutableEdgeId(pilotRow);
                if (string.Equals(pilotId, "NONE", StringComparison.OrdinalIgnoreCase))
                    return safeReadback;
                if (IsRuntimePolicyBlockedSymbol(ExtractTargetSymbol(pilotId)))
                    return safeReadback;

                safeReadback = HydrateProofLearningCandidateReadback(safeReadback, pilotRow);

                string currentId = ExtractDelimitedValue(safeReadback, "target").Replace(" ", "_");
                if (string.Equals(currentId, pilotId, StringComparison.OrdinalIgnoreCase))
                    return safeReadback;
                string target = BuildTargetFromEdgeId(pilotId);
                string blocker = FirstNonNone(ExtractRowValue(pilotRow, "blocker"), "NONE");
                string oos = FirstNonNone(ExtractRowValue(pilotRow, "oos"), ExtractDelimitedValue(safeReadback, "oos_status"), "OOS_NOT_VALIDATED");
                string oosFinality = FirstNonNone(ExtractRowValue(pilotRow, "oos_finality"), ExtractDelimitedValue(safeReadback, "oos_finality"), "NOT_FINAL");
                bool fastPilot = !string.Equals(oosFinality, "PASS", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(oos, "OOS_NOT_VALIDATED", StringComparison.OrdinalIgnoreCase)
                    || IsFastMakerPilotMemoryBlocker(blocker);
                if (fastPilot && (IsFastMakerPilotMemoryBlocker(blocker) || blocker.StartsWith("OOS_", StringComparison.OrdinalIgnoreCase)))
                    blocker = "NONE";
                safeReadback = SetDelimitedValue(safeReadback, "target", target);
                safeReadback = SetDelimitedValue(safeReadback, "target_class", fastPilot ? "Fast Maker Pilot" : (string.Equals(blocker, "NONE", StringComparison.OrdinalIgnoreCase) ? "Testnet Edge" : "Candidate"));
                safeReadback = SetDelimitedValue(safeReadback, "multi_edge_pool_top_testnet_edge", pilotRow);
                safeReadback = SetDelimitedValue(safeReadback, "public_blocker", blocker);
                safeReadback = SetDelimitedValue(safeReadback, "raw_blocker", blocker);
                safeReadback = SetDelimitedValue(safeReadback, "public_next_action", string.Equals(blocker, "NONE", StringComparison.OrdinalIgnoreCase) ? (fastPilot ? "RUN_FAST_MAKER_TESTNET_PILOT" : "RUN_CAPPED_PARALLEL_PROOF") : BuildReadyExecutionNextAction(blocker));
                safeReadback = SetDelimitedValue(safeReadback, "oos_status", oos);
                safeReadback = SetDelimitedValue(safeReadback, "oos_subtype", oos);
                safeReadback = SetDelimitedValue(safeReadback, "oos_finality", oosFinality);
                safeReadback = SetDelimitedValue(safeReadback, "why_no_trade", blocker);
                return safeReadback;
            }

            private static string BuildEndgameMainnetState(ExecutionSessionState session, string proofVerdict)
            {
                if (session == null)
                    return "LOCKED_NO_PROOF";
                if (string.Equals(proofVerdict, "PROOF_PASS", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(proofVerdict, "PROOF_STRONG_PASS", StringComparison.OrdinalIgnoreCase))
                    return "WAIT_OWNER_ARM";
                return "LOCKED_NO_PROOF";
            }
        }
    }
}
