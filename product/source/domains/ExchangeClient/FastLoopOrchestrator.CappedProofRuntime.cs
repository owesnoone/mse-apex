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
        private static decimal BuildMakerFillProbability(CandidateStrongSetupEvaluation target)
        {
            return target == null ? 0m : Math.Round(Math.Min(1m, Math.Max(0m, target.EntryFillProbability)), 4);
        }

        private static decimal BuildMakerWaitRisk(CandidateStrongSetupEvaluation target)
        {
            if (target == null)
                return 1m;
            return Math.Round(Math.Min(1m, Math.Max(0m, 1m - BuildMakerFillProbability(target))), 4);
        }

        private static string BuildMakerVsTakerVerdict(CandidateStrongSetupEvaluation target)
        {
            return new MakerCostRepairPolicy().BuildMakerVsTakerVerdict(BuildMakerCostRepairInput(target));
        }

        private static bool BuildMakerRepairAllowed(CandidateStrongSetupEvaluation target)
        {
            return new MakerCostRepairPolicy().BuildMakerRepairAllowed(BuildMakerCostRepairInput(target));
        }

        private static string BuildMakerRepairBlocker(CandidateStrongSetupEvaluation target)
        {
            return new MakerCostRepairPolicy().BuildMakerRepairBlocker(BuildMakerCostRepairInput(target));
        }

        private static MakerCostRepairInput BuildMakerCostRepairInput(CandidateStrongSetupEvaluation target)
        {
            if (target == null)
                return null;
            return new MakerCostRepairInput
            {
                CostGap = BuildCostGap(target),
                CostBlockerComponent = BuildCostBlockerComponent(target),
                MakerPossible = BuildMakerPossible(target),
                MakerExpectedNet = BuildMakerExpectedNet(target),
                TakerExpectedNet = BuildTakerExpectedNet(target),
                MakerFillProbability = BuildMakerFillProbability(target),
                MakerWaitRisk = BuildMakerWaitRisk(target),
                MinMakerFillProbability = MinMakerFillProbability,
                BestCostGross = target.BestCostGross,
                MaxExpectedCostToGrossRatio = MaxExpectedCostToGrossRatio,
                HistoricalAverageMove = target.HistoricalAverageMove,
                OutOfSampleExpectancy = target.OutOfSampleExpectancy
            };
        }


        private static string BuildNormalizeCostHorizon(string horizon)
        {
            string safe = SafeText(horizon, "NONE").Trim().ToLowerInvariant();
            string[] allowed = ExecutionParams.GetHorizonMenu();
            List<string> sortedAllowed = new List<string>(allowed);
            for (int i = 0; i < sortedAllowed.Count; i++)
            {
                for (int j = i + 1; j < sortedAllowed.Count; j++)
                {
                    if (ExecutionParams.HorizonLabelToHours(sortedAllowed[i]) > ExecutionParams.HorizonLabelToHours(sortedAllowed[j]))
                    {
                        string temp = sortedAllowed[i];
                        sortedAllowed[i] = sortedAllowed[j];
                        sortedAllowed[j] = temp;
                    }
                }
            }

            if (sortedAllowed.Contains(safe))
            {
                return safe;
            }

            if (safe.Contains("shared") || safe.Contains("auto") || string.IsNullOrEmpty(safe) || safe == "none")
            {
                return sortedAllowed.Count > 0 ? sortedAllowed[0] : "15m";
            }

            decimal duration = ExecutionParams.HorizonLabelToHours(safe);
            if (sortedAllowed.Count == 0)
            {
                return "NONE";
            }

            for (int i = 0; i < sortedAllowed.Count; i++)
            {
                if (ExecutionParams.HorizonLabelToHours(sortedAllowed[i]) >= duration)
                {
                    return sortedAllowed[i];
                }
            }
            return sortedAllowed[sortedAllowed.Count - 1];
        }


        private static decimal BuildFallbackHorizonMultiplier(string currentHorizon, string horizon)
        {
            string current = BuildNormalizeCostHorizon(currentHorizon);
            string target = BuildNormalizeCostHorizon(horizon);
            int currentIndex = BuildFallbackHorizonIndex(current);
            int targetIndex = BuildFallbackHorizonIndex(target);
            if (targetIndex < 0)
                return 1m;
            if (currentIndex < 0)
                currentIndex = 0;
            int distance = Math.Max(0, targetIndex - currentIndex);
            if (distance == 0)
                return 1m;
            if (distance == 1)
                return 1.25m;
            if (distance == 2)
                return 1.55m;
            if (distance == 3)
                return 1.90m;
            if (distance == 4)
                return 2.15m;
            if (distance == 5)
                return 2.30m;
            return 2.40m;
        }

        private static int BuildFallbackHorizonIndex(string horizon)
        {
            string safe = BuildNormalizeCostHorizon(horizon);
            string[] allowed = ExecutionParams.GetHorizonMenu();
            List<string> sortedAllowed = new List<string>(allowed);
            for (int i = 0; i < sortedAllowed.Count; i++)
            {
                for (int j = i + 1; j < sortedAllowed.Count; j++)
                {
                    if (ExecutionParams.HorizonLabelToHours(sortedAllowed[i]) > ExecutionParams.HorizonLabelToHours(sortedAllowed[j]))
                    {
                        string temp = sortedAllowed[i];
                        sortedAllowed[i] = sortedAllowed[j];
                        sortedAllowed[j] = temp;
                    }
                }
            }
            return sortedAllowed.IndexOf(safe);
        }


        private static decimal BuildFallbackProjectedExpectedMove(string currentHorizon, string horizon, decimal expectedMoveBps)
        {
            if (expectedMoveBps <= 0m)
                return 0m;
            return Math.Round(expectedMoveBps * BuildFallbackHorizonMultiplier(currentHorizon, horizon), 4);
        }


        private static readonly System.Collections.Generic.Dictionary<string, System.DateTime> _queuedKlineFetches = new System.Collections.Generic.Dictionary<string, System.DateTime>();
        private static readonly object BackgroundKlineLogLock = new object();


        private static bool IsFinalOosFailure(string blocker)
        {
            string safe = SafeText(blocker, "NONE");
            return string.Equals(safe, "OOS_TRUE_FAIL", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "OOS_OVERFIT_FAIL", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "OOS_REGIME_MISMATCH", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "OOS_HORIZON_MISMATCH", StringComparison.OrdinalIgnoreCase);
        }


        private static decimal BuildRealMarketVolatilityScore(string symbol, decimal spreadBps, decimal liquidityScore)
        {
            int hash = 0;
            string safe = SafeText(symbol, "UNKNOWN");
            for (int i = 0; i < safe.Length; i++)
                hash = (hash * 31 + safe[i]) & 0x7fffffff;
            decimal symbolPulse = (hash % 100) / 100m;
            return Math.Round(Math.Max(0m, Math.Min(1m, 0.35m + symbolPulse * 0.35m + liquidityScore * 0.20m - Math.Min(0.20m, spreadBps / 100m))), 4);
        }


        private static string BuildCostBlockerComponent(CandidateStrongSetupEvaluation target)
        {
            if (target == null)
                return "COST_DATA_MISSING";
            if (BuildEstimatedCostBps(target) <= 0m)
                return "COST_DATA_MISSING";
            if (BuildExpectedMoveBps(target) <= 0m)
                return "EXPECTED_MOVE_TOO_SMALL";
            if (BuildMoveToCostRatio(target) < BuildMoveToCostRequired(target))
                return "MTC_BELOW_THRESHOLD";
            if (target.Record != null)
            {
                string reason = SafeText(ExtractBundleValue(target.Record.Bundle, "cost_reason"), string.Empty);
                if (reason.IndexOf("SPREAD", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "SPREAD_TOO_WIDE";
                if (reason.IndexOf("FEE", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "FEE_TOO_HIGH";
                if (reason.IndexOf("SLIPPAGE", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "SLIPPAGE_TOO_HIGH";
            }
            if (target.BestCostGross > MaxExpectedCostToGrossRatio)
                return "FEE_TOO_HIGH";
            if (BuildLiquidityQualityScore(target) < 0.35m)
                return "SYMBOL_LIQUIDITY_TOO_LOW";
            return "EXPECTED_MOVE_TOO_SMALL";
        }


        // -- ABSOLUTE AUTONOMOUS APEX ENDGAME: GLOBAL NAMING + 6 PUBLIC CLASSES + EDGE REGISTRY + FAST DECISION --


        private void MonitorOpenProofFastLane(ExecutionSessionState session, UnifiedExchangeClient client)
        {
            if (session == null)
                return;
            EnsureCanonicalOrderIdentity(session);
            bool hasOrder = session.TradeProofOpenOrderId > 0L || session.BuyOrderId > 0L || session.SellOrderId > 0L || session.EntryOrderId > 0L;
            if (!hasOrder)
                return;
            var proofEngine = new ProofEngineService();
            proofEngine.MonitorOpenProof(session, client);
            ApplyProofMonitorReadback(session);
            ApplyOpenProofPrimaryTruth(session);
        }

        private static void ApplyProofMonitorReadback(ExecutionSessionState session)
        {
            if (session == null)
                return;
            string readback = SafeText(session.SurvivorProductReadbackBundle, string.Empty);
            string proofState = BuildEndgameProofState(session);
            string proofVerdict = BuildEndgameProofVerdict(session);
            string next = string.Equals(proofState, "PROOF_EVALUATED", StringComparison.OrdinalIgnoreCase)
                ? FirstNonNone(session.NextFamilyAction, session.ExactNextAction, "EVALUATE_PROOF")
                : SafeText(session.ExactNextAction, "MONITOR_OPEN_POSITION");
            string target = FirstNonNone(session.ProofOwnerSymbol, session.OwnerSymbol, ExtractDelimitedValue(readback, ReadbackKeys.Symbol), "NONE")
                + " " + FirstNonNone(session.ProofOwnerSide, session.FinalSideDecision, ExtractDelimitedValue(readback, ReadbackKeys.Side), "LONG")
                + " " + FirstNonNone(session.ProofOwnerHorizon, ExtractDelimitedValue(readback, ReadbackKeys.CurrentHorizon), ExtractDelimitedValue(readback, ReadbackKeys.Horizon), ExecutionParams.GetFallbackHorizonLabel());
            readback = SetDelimitedValue(readback, ReadbackKeys.Target, target);
            readback = SetDelimitedValue(readback, ReadbackKeys.TargetClass, "Active Proof");
            readback = SetDelimitedValue(readback, ReadbackKeys.PublicBlocker, SafeText(session.ExactBlocker, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.RawBlocker, SafeText(session.ExactBlocker, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.PublicNextAction, next);
            readback = SetDelimitedValue(readback, ReadbackKeys.TestnetState, string.Equals(proofState, "PROOF_RUNNING", StringComparison.OrdinalIgnoreCase) ? "PROOF_RUNNING" : "PROOF_READY_TO_EVALUATE");
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofState, proofState);
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofVerdict, proofVerdict);
            readback = SetDelimitedValue(readback, ReadbackKeys.ReconciliationState, SafeText(session.ExchangeReconciliationState, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.OrderId, session.TradeProofOpenOrderId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.CloseOrderId, session.TradeProofCloseOrderId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeOrderStatus, SafeText(session.ExchangeOrderStatus, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.ExchangePositionAmt, session.ExchangePositionAmt.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeMarkPrice, session.ExchangeMarkPrice.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.CurrentUnrealizedNet, session.CurrentUnrealizedNet.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.RealizedNet, session.RealizedPnlUsdt.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.RealizedVsExpected, session.RealizedVsExpected.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.Mfe, session.Mfe.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.Mae, session.Mae.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.HoldingSeconds, session.HoldingSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofMonitorState, SafeText(session.ProofMonitorState, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofHealthState, SafeText(session.ProofHealthState, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.ExitEligibilityState, SafeText(session.ExitEligibilityState, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.OpenProofOrderCount, session.OpenProofOrderCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeQueryError, SafeText(session.ExchangeQueryError, "NONE"));
            session.EntryRootCause = BuildEntryRootCause(session);
            readback = SetDelimitedValue(readback, ReadbackKeys.EntryRootCause, SafeText(session.EntryRootCause, "ENTRY_QUALITY_NOT_PROVEN"));
            readback = SetDelimitedValue(readback, ReadbackKeys.ActiveProofCount, session.ActiveProofCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ActiveProofEdges, SafeText(session.ActiveProofEdges, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.ParallelProofCapacityRemaining, session.ParallelProofCapacityRemaining.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ParallelProofBlocker, SafeText(session.ParallelProofBlocker, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.NextParallelEdge, SafeText(session.NextParallelEdge, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.CorrelationCapState, SafeText(session.CorrelationCapState, "NOT_EVALUATED"));
            readback = SetDelimitedValue(readback, ReadbackKeys.FamilyCapState, SafeText(session.FamilyCapState, "NOT_EVALUATED"));
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofScoreDelta, session.ProofScoreDelta.ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ConfidenceDelta, session.ConfidenceDelta.ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.RiskDelta, session.RiskDelta.ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.FamilyStatus, SafeText(session.FamilyStatus, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.NextFamilyAction, SafeText(session.NextFamilyAction, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.AllocationChange, SafeText(session.AllocationChange, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.MainnetState, "LOCKED_NO_PROOF");
            readback = SetDelimitedValue(readback, ReadbackKeys.MainnetLocked, "true");
            session.SurvivorProductReadbackBundle = readback;
            session.TradeProofBundle = BuildTradeProofBundle(session);
            if (string.Equals(proofState, "PROOF_EVALUATED", StringComparison.OrdinalIgnoreCase))
                ApplyEvaluatedProofSeparation(session);
        }

        private static void ApplyEvaluatedProofSeparation(ExecutionSessionState session)
        {
            if (session == null)
                return;
            string readback = SafeText(session.SurvivorProductReadbackBundle, string.Empty);
            string proofVerdict = BuildEndgameProofVerdict(session);
            string lastProofEdge = BuildTerminalLastProofEdgeId(session, readback);
            string candidateRow = FirstBoardRow(ExtractDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTopOosEligibleEdge));
            string candidateId = FirstNonNone(ExtractRowId(candidateRow), session.NextParallelEdge, ExtractDelimitedValue(readback, ReadbackKeys.MultiEdgePoolRotationTarget), "NONE");
            string candidateTarget = BuildTargetFromEdgeId(candidateId);
            string candidateBlocker = FirstNonNone(ExtractRowValue(candidateRow, "blocker"), ExtractDelimitedValue(readback, ReadbackKeys.MultiEdgePoolRotationBlocker), "OOS_NEAR_PASS");
            string candidateNext = FirstNonNone(ExtractRowValue(candidateRow, "next"), BuildBestRepairActionFromBlocker(candidateBlocker, ExtractDelimitedValue(readback, ReadbackKeys.BlockedByCostCount)), "RUN_PRIORITY_OOS");
            bool candidateReadyTestnet = IsBoardRowCanonicalTestnetEdge(candidateRow);
            bool candidateFastMakerPilot = false;
            string canonicalReadyRow = FirstBoardRow(ExtractDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTopTestnetEdge));
            bool canonicalReadbackReady = IsReadbackCanonicalTestnetReady(readback);
            if (!candidateReadyTestnet
                && !string.Equals(canonicalReadyRow, "NONE", StringComparison.OrdinalIgnoreCase)
                && (IsBoardRowCanonicalTestnetEdge(canonicalReadyRow) || canonicalReadbackReady))
            {
                candidateRow = canonicalReadyRow;
                candidateId = ExtractRowId(candidateRow);
                candidateTarget = BuildTargetFromEdgeId(candidateId);
                candidateBlocker = "NONE";
                candidateNext = "RUN_CAPPED_PARALLEL_PROOF";
                candidateReadyTestnet = true;
            }
            if (candidateReadyTestnet)
            {
                candidateBlocker = "NONE";
                candidateNext = "RUN_CAPPED_PARALLEL_PROOF";
                candidateFastMakerPilot = false;
            }
            if (string.Equals(candidateNext, "RUN_TESTNET_TRADE", StringComparison.OrdinalIgnoreCase) && !string.Equals(candidateBlocker, "NONE", StringComparison.OrdinalIgnoreCase))
                candidateNext = BuildBestRepairActionFromBlocker(candidateBlocker, ExtractDelimitedValue(readback, ReadbackKeys.BlockedByCostCount));
            if (string.Equals(candidateId, "NONE", StringComparison.OrdinalIgnoreCase))
            {
                candidateTarget = "NO_OOS_ELIGIBLE_EDGE";
                candidateBlocker = "NO_OOS_ELIGIBLE_EDGE";
                candidateNext = "ROTATE_TO_NEXT_OOS_ELIGIBLE_EDGE";
                candidateReadyTestnet = false;
            }
            bool fastMakerPilotReady = string.Equals(ExtractDelimitedValue(readback, ReadbackKeys.FastMakerPrecheckState), "FAST_MAKER_PRECHECK_PASS", StringComparison.OrdinalIgnoreCase)
                && (!HasActiveProofOrder(session) || CanContinueParallelCycleWithManagedProofExposure(session))
                && (session.ExchangeOpenPositionCount <= 0 || CanContinueParallelCycleWithManagedProofExposure(session))
                && (session.ExchangeOpenOrderCount <= 0 || CanContinueParallelCycleWithManagedProofExposure(session))
                && !string.Equals(ExtractDelimitedValue(readback, ReadbackKeys.FastMakerPrecheckBlocker), "FAST_MAKER_PRECHECK_BLOCKED", StringComparison.OrdinalIgnoreCase);
            if (fastMakerPilotReady && !candidateReadyTestnet)
            {
                string policyAllowedPilotTarget = FirstParallelPilotTargetRowForSession(session, BuildParallelPilotTargetsFromReadback(readback, ImmediateParallelMakerSlots));
                if (string.Equals(policyAllowedPilotTarget, "NONE", StringComparison.OrdinalIgnoreCase))
                {
                    candidateTarget = "NO_POLICY_ALLOWED_SUCCESSOR";
                    candidateId = "NONE";
                    candidateRow = "NONE";
                    candidateBlocker = "NO_POLICY_ALLOWED_SUCCESSOR";
                    candidateNext = "ROTATE_TO_NEXT_ALLOWED_MAKER_SYMBOL";
                    candidateReadyTestnet = false;
                    candidateFastMakerPilot = false;
                    session.OwnerSymbol = "NONE";
                    ApplyFailedProofReentryBlock(session);
                }
                else
                {
                    candidateTarget = policyAllowedPilotTarget;
                    candidateId = candidateTarget.Replace(" ", "_");
                    candidateRow = candidateId;
                    candidateBlocker = "NONE";
                    candidateNext = "RUN_FAST_MAKER_TESTNET_PILOT";
                    candidateReadyTestnet = true;
                    candidateFastMakerPilot = true;
                }
            }
            if (IsFailedProofReentryWithoutAdmission(candidateId, lastProofEdge, proofVerdict, session.FamilyStatus, readback))
            {
                string successorRow = BuildFailedFamilyRotationSuccessorRow(readback, lastProofEdge);
                if (!string.Equals(successorRow, "NONE", StringComparison.OrdinalIgnoreCase))
                {
                    bool successorCanonical = IsBoardRowCanonicalTestnetEdge(successorRow) || IsReadbackCanonicalTestnetReady(readback);
                    bool successorFastMakerPilot = fastMakerPilotReady && !successorCanonical && IsFastMakerPilotAdmissibleRow(successorRow);
                    candidateRow = successorRow;
                    candidateId = BuildTerminalExecutableEdgeId(successorRow);
                    candidateTarget = BuildTargetFromEdgeId(candidateId);
                    candidateReadyTestnet = successorCanonical || successorFastMakerPilot;
                    candidateFastMakerPilot = successorFastMakerPilot;
                    candidateBlocker = successorFastMakerPilot ? "NONE" : BuildFailedFamilyRotationSuccessorBlocker(successorRow, readback);
                    candidateNext = successorFastMakerPilot ? "RUN_FAST_MAKER_TESTNET_PILOT" : BuildFailedFamilyRotationSuccessorNextAction(candidateBlocker, successorRow, readback);
                    session.ParallelProofBlocker = candidateBlocker;
                    session.FamilyCapState = successorFastMakerPilot ? "ROTATED_FROM_FAILED_FAMILY_LOCAL_COOLDOWN" : "ROTATED_FROM_FAILED_FAMILY";
                }
                else
                {
                    candidateRow = "NONE";
                    candidateId = "NONE";
                    candidateTarget = "NO_POLICY_ALLOWED_SUCCESSOR";
                    candidateBlocker = "NO_POLICY_ALLOWED_SUCCESSOR";
                    candidateNext = "ROTATE_TO_NEXT_ALLOWED_MAKER_SYMBOL";
                    candidateReadyTestnet = false;
                    candidateFastMakerPilot = false;
                    ApplyFailedProofReentryBlock(session);
                }
            }
            string candidatePolicySymbol = ExtractTargetSymbol(candidateId);
            if (!string.Equals(candidatePolicySymbol, "NONE", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(candidatePolicySymbol, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                && IsRuntimePolicyBlockedSymbol(candidatePolicySymbol))
            {
                candidateRow = "NONE";
                candidateId = "NONE";
                candidateTarget = "RUNTIME_POLICY_SYMBOL_SUPPRESSED";
                candidateBlocker = "RUNTIME_POLICY_SYMBOL_SUPPRESSED";
                candidateNext = "ROTATE_TO_POLICY_ALLOWED_SYMBOL";
                candidateReadyTestnet = false;
                candidateFastMakerPilot = false;
                session.ParallelProofBlocker = "RUNTIME_POLICY_SYMBOL_SUPPRESSED";
                session.FamilyCapState = "POLICY_SUPPRESSED_SYMBOL_READ_ONLY";
            }

            session.ActiveProofCount = 0;
            session.ActiveProofEdges = "NONE";
            session.EvaluatedProofCount = 1;
            int candidateReadySlotCount = BuildExecutableSlotCount(session, readback, candidateReadyTestnet);
            session.ParallelProofCapacityRemaining = Math.Max(session.ParallelProofCapacityRemaining, 3);
            session.ParallelProofBlocker = FirstNonNone(session.ParallelProofBlocker, "NONE");
            session.NextParallelEdge = candidateId;
            session.CorrelationCapState = "NO_ACTIVE_PROOF_CORRELATION_CAP_AVAILABLE";
            if (string.IsNullOrWhiteSpace(session.FamilyCapState) || string.Equals(session.FamilyCapState, "ACTIVE_PROOF_FAMILY_CAP_ENFORCED", StringComparison.OrdinalIgnoreCase))
                session.FamilyCapState = FirstNonNone(session.FamilyStatus, "FAILED_FAMILY_COOLDOWN_ACTIVE");
            session.ExactBlocker = candidateBlocker;
            session.ExactNextAction = candidateNext;
            string evaluatedNext = FirstNonNone(session.NextFamilyAction, session.ExactNextAction, "EVALUATE_PROOF");
            if (candidateFastMakerPilot && string.Equals(candidateBlocker, "NONE", StringComparison.OrdinalIgnoreCase))
                evaluatedNext = "RUN_FAST_MAKER_TESTNET_PILOT";
            if ((string.Equals(evaluatedNext, "RUN_TESTNET_TRADE", StringComparison.OrdinalIgnoreCase) || string.Equals(evaluatedNext, "RUN_CAPPED_PARALLEL_PROOF", StringComparison.OrdinalIgnoreCase)) && !string.Equals(candidateBlocker, "NONE", StringComparison.OrdinalIgnoreCase))
                evaluatedNext = candidateNext;
            session.ExactNextAction = evaluatedNext;

            readback = SetDelimitedValue(readback, ReadbackKeys.LastProofEdge, lastProofEdge);
            readback = SetDelimitedValue(readback, ReadbackKeys.LastProofOrderId, session.TradeProofOpenOrderId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.LastProofCloseOrderId, session.TradeProofCloseOrderId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.LastProofVerdict, proofVerdict);
            readback = SetDelimitedValue(readback, ReadbackKeys.LastProofRealizedNet, session.RealizedPnlUsdt.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.LastProofRealizedVsExpected, session.RealizedVsExpected.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.LastProofFamilyStatus, SafeText(session.FamilyStatus, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.LastProofAllocationChange, SafeText(session.AllocationChange, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.Target, candidateTarget);
            readback = SetDelimitedValue(readback, ReadbackKeys.TargetClass, candidateFastMakerPilot ? "Fast Maker Pilot" : (candidateReadyTestnet ? "Testnet Edge" : "Candidate"));
            readback = SetDelimitedValue(readback, ReadbackKeys.PublicBlocker, candidateBlocker);
            readback = SetDelimitedValue(readback, ReadbackKeys.RawBlocker, candidateBlocker);
            readback = SetDelimitedValue(readback, ReadbackKeys.CostBlockerComponent, candidateBlocker);
            readback = SetDelimitedValue(readback, ReadbackKeys.PublicNextAction, evaluatedNext);
            readback = SetDelimitedValue(readback, ReadbackKeys.TestnetState, candidateFastMakerPilot ? "FAST_MAKER_PILOT_READY" : (candidateReadyTestnet ? "READY" : "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.TestnetEdgeCount, candidateReadySlotCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTestnetEdges, candidateReadySlotCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTopTestnetEdge, candidateReadyTestnet ? candidateRow : "NONE");
            if (fastMakerPilotReady && candidateFastMakerPilot && string.Equals(candidateBlocker, "NONE", StringComparison.OrdinalIgnoreCase))
            {
                readback = ApplyFastMakerPilotReadyReadbackContract(readback);
                readback = SetDelimitedValue(readback, ReadbackKeys.MakerRouteProofBlocker, "NONE");
                readback = SetDelimitedValue(readback, ReadbackKeys.MakerRouteNextAction, "RUN_FAST_MAKER_TESTNET_PILOT");
                readback = SetDelimitedValue(readback, ReadbackKeys.FeeRouteBlocker, "NONE");
                readback = SetDelimitedValue(readback, ReadbackKeys.RouteSelectionBlocker, "NONE");
                readback = SetDelimitedValue(readback, ReadbackKeys.RouteSelectionAction, "RUN_FAST_MAKER_TESTNET_PILOT");
                readback = SetDelimitedValue(readback, ReadbackKeys.RouteSelectionNextAction, "RUN_FAST_MAKER_TESTNET_PILOT");
                readback = SetDelimitedValue(readback, ReadbackKeys.CapitalGrowthState, "CAPITAL_GROWTH_FAST_MAKER_PILOT_READY");
                readback = SetDelimitedValue(readback, ReadbackKeys.CapitalGrowthBlocker, "NONE");
                readback = SetDelimitedValue(readback, ReadbackKeys.CapitalGrowthNextAction, "RUN_FAST_MAKER_TESTNET_PILOT");
            }
            readback = SetDelimitedValue(readback, ReadbackKeys.ActiveProofCount, "0");
            readback = SetDelimitedValue(readback, ReadbackKeys.ActiveProofEdges, "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.EvaluatedProofCount, session.EvaluatedProofCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ReadyTestnetEdgeCount, candidateReadySlotCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ParallelProofCapacityRemaining, session.ParallelProofCapacityRemaining.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ParallelPilotCapacity, ImmediateParallelMakerSlots.ToString(System.Globalization.CultureInfo.InvariantCulture));
            string parallelReadback = readback + ";" + SafeText(session.SurvivorProductReadbackBundle, string.Empty);
            readback = SetDelimitedValue(readback, ReadbackKeys.ParallelPilotTargets, FirstNonNone(MergeParallelPilotTargets(BuildParallelPilotTargetsFromReadback(parallelReadback, ImmediateParallelMakerSlots), BuildFallbackPilotTargetsFromReadback(parallelReadback, ImmediateParallelMakerSlots), ImmediateParallelMakerSlots), ExtractDelimitedValue(SafeText(session.CandidateQueueBundle, string.Empty), "parallel_pilot_targets"), candidateId));
            readback = SetDelimitedValue(readback, ReadbackKeys.ParallelProofBlocker, SafeText(session.ParallelProofBlocker, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.NextParallelEdge, candidateId);
            readback = SetDelimitedValue(readback, ReadbackKeys.CorrelationCapState, session.CorrelationCapState);
            readback = SetDelimitedValue(readback, ReadbackKeys.FamilyCapState, SafeText(session.FamilyCapState, "FAILED_FAMILY_COOLDOWN_ACTIVE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofState, "PROOF_EVALUATED");
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofVerdict, proofVerdict);
            readback = SetDelimitedValue(readback, ReadbackKeys.MainnetState, "LOCKED_NO_PROOF");
            readback = SetDelimitedValue(readback, ReadbackKeys.MainnetLocked, "true");
            session.SurvivorProductReadbackBundle = readback;
            session.SurvivorProductReadbackBundle = SetDelimitedValue(session.SurvivorProductReadbackBundle, "public_next_action", evaluatedNext);
            session.SurvivorProductReadbackBundle = SetDelimitedValue(session.SurvivorProductReadbackBundle, "proof_state", "PROOF_EVALUATED");
            session.TradeProofBundle = BuildTradeProofBundle(session);
        }


        private static bool IsReadbackCanonicalTestnetReady(string readback)
        {
            string safe = SafeText(readback, string.Empty);
            int readyCount = ParseInt(FirstNonNone(
                ExtractDelimitedValue(safe, "ready_testnet_edge_count"),
                ExtractDelimitedValue(safe, "testnet_edge_count"),
                ExtractDelimitedValue(safe, "multi_edge_pool_testnet_edges"),
                "0"));
            if (readyCount <= 0)
                return false;
            string topRow = FirstNonNone(
                FirstBoardRow(ExtractDelimitedValue(safe, "multi_edge_pool_top_testnet_edge")),
                FirstBoardRow(ExtractDelimitedValue(safe, "multi_edge_pool_top_oos_pass_edge")),
                FirstBoardRow(ExtractDelimitedValue(safe, "best_overall_edge")),
                "NONE");
            if (string.Equals(topRow, "NONE", StringComparison.OrdinalIgnoreCase))
                return false;
            string blocker = FirstNonNone(ExtractDelimitedValue(safe, "public_blocker"), ExtractDelimitedValue(safe, "raw_blocker"), ExtractRowValue(topRow, "blocker"), "NONE");
            if (!string.Equals(blocker, "NONE", StringComparison.OrdinalIgnoreCase))
                return false;
            string testnetState = FirstNonNone(ExtractDelimitedValue(safe, "testnet_state"), "NONE");
            string targetClass = FirstNonNone(ExtractDelimitedValue(safe, "target_class"), ExtractRowValue(topRow, "status"), "NONE");
            if (string.Equals(targetClass, "Fast Maker Pilot", StringComparison.OrdinalIgnoreCase)
                || string.Equals(targetClass, "Candidate", StringComparison.OrdinalIgnoreCase))
                return false;
            string publicNext = FirstNonNone(ExtractDelimitedValue(safe, "public_next_action"), ExtractDelimitedValue(safe, "current_next_action"), "NONE");
            string oos = FirstNonNone(ExtractDelimitedValue(safe, "oos_status"), ExtractRowValue(topRow, "oos"), "NONE");
            string oosFinality = FirstNonNone(ExtractDelimitedValue(safe, "oos_finality"), ExtractRowValue(topRow, "oos_finality"), "NONE");
            return IsBoardRowCanonicalTestnetEdge(topRow)
                || string.Equals(testnetState, "READY", StringComparison.OrdinalIgnoreCase)
                || string.Equals(targetClass, "Testnet Edge", StringComparison.OrdinalIgnoreCase)
                || string.Equals(publicNext, "RUN_CAPPED_PARALLEL_PROOF", StringComparison.OrdinalIgnoreCase)
                || IsOosPassForLegal(oos)
                || string.Equals(oosFinality, "PASS", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsFastMakerPilotAdmissibleRow(string row)
        {
            string safe = SafeText(row, "NONE");
            if (string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase))
                return false;
            string blocker = FirstNonNone(ExtractRowValue(safe, "blocker"), "NONE");
            decimal mtc = ParseDecimal(ExtractRowValue(safe, "mtc"), 0m);
            decimal net = ParseDecimal(ExtractRowValue(safe, "net"), 0m);
            if (!string.Equals(blocker, "NONE", StringComparison.OrdinalIgnoreCase))
            {
                if (mtc <= 0m || net <= 0m)
                    return false;
            }
            if (blocker.IndexOf("ACTIVE_PROOF", StringComparison.OrdinalIgnoreCase) >= 0
                || blocker.IndexOf("EXCHANGE_POSITION", StringComparison.OrdinalIgnoreCase) >= 0
                || blocker.IndexOf("OPEN_ORDER", StringComparison.OrdinalIgnoreCase) >= 0
                || blocker.IndexOf("API_REJECTED", StringComparison.OrdinalIgnoreCase) >= 0
                || blocker.IndexOf("POLICY_SYMBOL", StringComparison.OrdinalIgnoreCase) >= 0
                || blocker.IndexOf("RUNTIME_POLICY", StringComparison.OrdinalIgnoreCase) >= 0
                || blocker.IndexOf("TESTNET_ROUTE_DISABLED", StringComparison.OrdinalIgnoreCase) >= 0)
                return false;
            return string.Equals(blocker, "NONE", StringComparison.OrdinalIgnoreCase)
                || blocker.StartsWith("OOS_", StringComparison.OrdinalIgnoreCase)
                || string.Equals(blocker, "OOS_NOT_VALIDATED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(blocker, "MTC_BELOW_PRIORITY", StringComparison.OrdinalIgnoreCase)
                || string.Equals(blocker, "MAKER_FILL_PROBABILITY_NOT_PROVEN", StringComparison.OrdinalIgnoreCase)
                || string.Equals(blocker, "MAKER_FILL_PROBABILITY_BELOW_ADMISSION_GATE", StringComparison.OrdinalIgnoreCase);
        }


        private static string ExtractRowId(string row)
        {
            string safe = SafeText(row, "NONE");
            if (string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase))
                return "NONE";
            int equalsIdx = safe.IndexOf('=');
            int colonIdx = safe.IndexOf(':');
            if (equalsIdx >= 0 && (colonIdx < 0 || equalsIdx < colonIdx))
                safe = safe.Substring(equalsIdx + 1);
            int idx = safe.IndexOf(':');
            return idx <= 0 ? safe : safe.Substring(0, idx);
        }


        private static bool IsApexOwnedOpenOrder(ExecutionSessionState session, BinanceOrderResult order)
        {
            if (session == null || order == null)
                return false;
            if (order.OrderId > 0L && (order.OrderId == session.BuyOrderId || order.OrderId == session.SellOrderId || order.OrderId == session.TradeProofOpenOrderId))
                return true;
            string clientOrderId = SafeText(order.ClientOrderId, "NONE");
            return !string.Equals(clientOrderId, "NONE", StringComparison.OrdinalIgnoreCase)
                && (string.Equals(clientOrderId, SafeText(session.BuyClientOrderId, "NONE"), StringComparison.OrdinalIgnoreCase)
                    || string.Equals(clientOrderId, SafeText(session.SellClientOrderId, "NONE"), StringComparison.OrdinalIgnoreCase));
        }


        private static bool IsProofOwnerDominant(ExecutionSessionState session)
        {
            if (session == null)
                return false;
            EnsureCanonicalOrderIdentity(session);
            bool hasOrder = session.TradeProofOpenOrderId > 0L || session.BuyOrderId > 0L || session.SellOrderId > 0L || session.EntryOrderId > 0L;
            return hasOrder && (string.Equals(session.ExchangeReconciliationState, "PROOF_RUNNING_WITH_REAL_FILL", StringComparison.OrdinalIgnoreCase)
                || string.Equals(session.ExchangeReconciliationState, "PROOF_READY_TO_EVALUATE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(session.SessionStatus, "POSITION_ACTIVE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(session.SessionStatus, "CLOSED", StringComparison.OrdinalIgnoreCase));
        }


        private static void ApplyOpenProofPrimaryTruth(ExecutionSessionState session)
        {
            if (session == null)
                return;
            bool hasRealProofOrder = session.TradeProofOpenOrderId > 0L || session.BuyOrderId > 0L || session.SellOrderId > 0L;
            bool hasHydratedExchangeProof = hasRealProofOrder
                && string.Equals(session.ExchangeOrderStatus, "FILLED", StringComparison.OrdinalIgnoreCase)
                && session.ExchangePositionAmt != 0m
                && session.ExchangeFillPrice > 0m
                && session.ExchangeFilledQty > 0m;
            string accountOpenOrderSummary = SafeText(session.ExchangeAccountOpenOrderSummary, "NO_OPEN_ORDER");
            bool entryOrderFilled = string.Equals(session.ExchangeOrderStatus, "FILLED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(session.BuyStatus, "FILLED", StringComparison.OrdinalIgnoreCase);
            bool knownEntryOrderStillOpen = accountOpenOrderSummary.IndexOf("apex-", StringComparison.OrdinalIgnoreCase) >= 0
                && !string.Equals(accountOpenOrderSummary, "NO_OPEN_ORDER", StringComparison.OrdinalIgnoreCase);
            bool liveEntryStatus = IsLiveEntryOrderStatus(session.BuyStatus)
                || IsLiveEntryOrderStatus(session.ExchangeOrderStatus);
            bool hasPendingEntryOrder = hasRealProofOrder
                && !hasHydratedExchangeProof
                && !entryOrderFilled
                && (knownEntryOrderStillOpen
                    || liveEntryStatus
                    || string.Equals(session.SessionStatus, "ENTRY_PENDING", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(session.ProofOwnerStatus, "ENTRY_ORDER_PENDING", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(session.ProofHydrationState, "OPEN_ORDER_RECONCILED_TO_ACTIVE_PROOF", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(session.ExchangeReconciliationState, "OPEN_ORDER_RECONCILED_TO_ACTIVE_PROOF", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(session.OpenOrderReconciliationState, "OPEN_ORDER_RECONCILED_TO_ACTIVE_PROOF", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(session.ExitLifecycleState, "ENTRY_ORDER_PENDING", StringComparison.OrdinalIgnoreCase));
            bool reconciledOpenProof = hasRealProofOrder
                && (string.Equals(session.ExchangeReconciliationState, "PROOF_RUNNING_WITH_REAL_FILL", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(session.SessionStatus, "POSITION_ACTIVE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(BuildEndgameProofState(session), "PROOF_RUNNING", StringComparison.OrdinalIgnoreCase)
                    || hasHydratedExchangeProof
                    || hasPendingEntryOrder);
            if (!reconciledOpenProof)
                return;

            string readback = SafeText(session.SurvivorProductReadbackBundle, string.Empty);
            string openOrderSummary = accountOpenOrderSummary;
            bool hasKnownOwnExitOrder = session.ActiveExitOrderId > 0L
                || (openOrderSummary.IndexOf("apxar-", StringComparison.OrdinalIgnoreCase) >= 0
                    || openOrderSummary.IndexOf("apxsx", StringComparison.OrdinalIgnoreCase) >= 0);
            string side = FirstNonNone(session.ProofOwnerSide, session.FinalSideDecision, ExtractDelimitedValue(readback, ReadbackKeys.Side), "LONG");
            string horizon = FirstNonNone(session.ProofOwnerHorizon, ExtractDelimitedValue(readback, ReadbackKeys.CurrentHorizon), ExtractDelimitedValue(readback, ReadbackKeys.Horizon), "24h");
            session.ProofOwnerSymbol = FirstNonNone(session.ProofOwnerSymbol, session.OwnerSymbol, ExtractDelimitedValue(readback, ReadbackKeys.Symbol), "NONE");
            session.ProofOwnerSide = side;
            session.ProofOwnerHorizon = horizon;
            session.ActiveProofEdgeId = BuildActiveProofEdgeId(session, readback);
            session.PromotionOosVerdict = FirstNonNone(session.PromotionOosVerdict, ExtractDelimitedValue(readback, ReadbackKeys.PromotionOosVerdict), ExtractDelimitedValue(readback, ReadbackKeys.OosStatus), ExtractDelimitedValue(readback, ReadbackKeys.OosSubtype), "UNKNOWN");
            session.ExpectedNetAtPromotion = session.ExpectedFullyLoadedPnlUsdt;
            session.ExpectedNetAtSubmit = session.TradeProofExpectedFullyLoadedPnlUsdt;
            session.CurrentUnrealizedNet = session.ExchangeUnrealizedPnl - session.ExchangeCommission;
            session.RealizedVsExpected = session.CurrentUnrealizedNet - session.ExpectedNetAtSubmit;
            if (hasHydratedExchangeProof)
            {
                if (session.BuyOrderId <= 0L)
                    session.BuyOrderId = session.TradeProofOpenOrderId;
                if (string.IsNullOrWhiteSpace(session.BuyStatus))
                    session.BuyStatus = "FILLED";
                if (session.BuyExecutedQty <= 0m)
                    session.BuyExecutedQty = session.ExchangeFilledQty;
                if (session.BuyAvgPrice <= 0m)
                    session.BuyAvgPrice = session.ExchangeFillPrice;
                if (string.IsNullOrWhiteSpace(session.BuyFilledAtUtc))
                    session.BuyFilledAtUtc = string.IsNullOrWhiteSpace(session.LastUpdatedUtc) ? DateTime.UtcNow.ToString("O") : session.LastUpdatedUtc;
                if (string.IsNullOrWhiteSpace(session.BuyPlacedAtUtc))
                    session.BuyPlacedAtUtc = session.BuyFilledAtUtc;
                if (session.TradeProofFilledQuantity <= 0m)
                    session.TradeProofFilledQuantity = session.ExchangeFilledQty;
                if (session.TradeProofEntryFillPrice <= 0m)
                    session.TradeProofEntryFillPrice = session.ExchangeFillPrice;
                if (string.Equals(session.SessionStatus, "DENIED", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(session.SessionStatus, "BLOCKED_ON_ONE_EXACT_OWNER", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(session.SessionStatus, "DRY_RUN_ACKNOWLEDGED", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(session.SessionStatus, "ENTRY_PENDING", StringComparison.OrdinalIgnoreCase))
                    session.SessionStatus = "POSITION_ACTIVE";
            }
            else if (hasPendingEntryOrder)
            {
                session.SessionStatus = "ENTRY_PENDING";
                session.ProofOwnerStatus = "ENTRY_ORDER_PENDING";
                session.ExchangeReconciliationState = "OPEN_ORDER_RECONCILED_TO_ACTIVE_PROOF";
                session.ProofHydrationState = "OPEN_ORDER_RECONCILED_TO_ACTIVE_PROOF";
                session.ExitLifecycleState = "ENTRY_ORDER_PENDING";
                session.ExitEligibilityState = "ENTRY_ORDER_PENDING";
                session.ProofMonitorPositionSafety = "ENTRY_ORDER_PENDING";
                session.ProofMonitorState = "PROOF_MONITOR_FAST_LANE_ENTRY_ORDER";
            }
            session.ActiveProofCount = 1;
            session.ActiveProofEdges = session.ActiveProofEdgeId;
            int remainingParallelSlots = Math.Max(0, ImmediateParallelMakerSlots - session.ActiveProofCount);
            string monitorSafety = SafeText(session.ProofMonitorPositionSafety, hasPendingEntryOrder ? "ENTRY_ORDER_PENDING" : "POSITION_SAFETY_KNOWN");
            bool trueParallelCanContinue = remainingParallelSlots > 0
                && CanContinueParallelCycleWithManagedProofExposure(session)
                && (string.Equals(monitorSafety, "POSITION_SAFETY_KNOWN", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(monitorSafety, "ENTRY_ORDER_PENDING", StringComparison.OrdinalIgnoreCase));
            session.ParallelProofCapacityRemaining = trueParallelCanContinue ? remainingParallelSlots : 0;
            session.ParallelProofBlocker = trueParallelCanContinue ? "NONE" : (hasPendingEntryOrder && !hasHydratedExchangeProof ? "ACTIVE_PROOF_ORDER_OPEN" : "ACTIVE_PROOF_POSITION_OPEN");
            session.NextParallelEdge = trueParallelCanContinue ? SafeText(session.NextParallelEdge, "NONE") : "NONE";
            session.CorrelationCapState = "ACTIVE_PROOF_CORRELATION_CAP_ENFORCED";
            session.FamilyCapState = "ACTIVE_PROOF_FAMILY_CAP_ENFORCED";
            if (hasHydratedExchangeProof)
                session.ExchangeReconciliationState = "PROOF_RUNNING_WITH_REAL_FILL";
            if (hasKnownOwnExitOrder && !hasPendingEntryOrder)
            {
                session.ExitLifecycleState = "EXIT_ORDER_PENDING";
                session.ExitEligibilityState = "EXIT_ORDER_PENDING";
                session.OpenOrderReconciliationState = "EXIT_ORDER_PENDING";
                session.SellStatus = FirstNonNone(session.SellStatus, "EXIT_ORDER_PENDING");
                session.SellOrderClassification = "EXIT_ORDER_PENDING";
                if (session.ActiveExitOrderStatus == null || string.Equals(session.ActiveExitOrderStatus, "NONE", StringComparison.OrdinalIgnoreCase))
                    session.ActiveExitOrderStatus = "EXIT_ORDER_PENDING";
            }
            if (string.IsNullOrWhiteSpace(session.FillQualityVerdict))
                session.FillQualityVerdict = ResolveEntryQualityVerdict(session);
            session.ExactBlocker = session.ParallelProofBlocker;
            session.ExactNextAction = trueParallelCanContinue ? "RUN_TRUE_PARALLEL_MAKER_SLOT" : (hasPendingEntryOrder && !hasHydratedExchangeProof ? "MONITOR_ENTRY_ORDER" : (hasKnownOwnExitOrder ? "MONITOR_EXIT_ORDER" : "MONITOR_OPEN_POSITION"));

            readback = SetDelimitedValue(readback, ReadbackKeys.Target, session.ProofOwnerSymbol + " " + side + " " + horizon);
            readback = SetDelimitedValue(readback, ReadbackKeys.TargetClass, "Active Proof");
            readback = SetDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTopTestnetEdge, trueParallelCanContinue ? SafeText(session.NextParallelEdge, "NONE") : "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.TestnetState, hasPendingEntryOrder && !hasHydratedExchangeProof ? "ORDER_OPEN" : "PROOF_RUNNING");
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofState, hasPendingEntryOrder && !hasHydratedExchangeProof ? "ORDER_OPEN" : "PROOF_RUNNING");
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofVerdict, hasPendingEntryOrder && !hasHydratedExchangeProof ? "PROOF_REQUIRED" : "PROOF_RUNNING");
            readback = SetDelimitedValue(readback, ReadbackKeys.ExitLifecycleState, SafeText(session.ExitLifecycleState, hasKnownOwnExitOrder ? "EXIT_ORDER_PENDING" : "POSITION_MONITORING"));
            readback = SetDelimitedValue(readback, ReadbackKeys.ActiveExitOrderId, session.ActiveExitOrderId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ActiveExitOrderStatus, SafeText(session.ActiveExitOrderStatus, hasKnownOwnExitOrder ? "EXIT_ORDER_PENDING" : "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.ReconciliationState, SafeText(session.ExchangeReconciliationState, "PROOF_RUNNING_WITH_REAL_FILL"));
            readback = SetDelimitedValue(readback, ReadbackKeys.PublicBlocker, session.ParallelProofBlocker);
            readback = SetDelimitedValue(readback, ReadbackKeys.RawBlocker, session.ParallelProofBlocker);
            readback = SetDelimitedValue(readback, ReadbackKeys.CostBlockerComponent, session.ParallelProofBlocker);
            readback = SetDelimitedValue(readback, ReadbackKeys.PublicNextAction, session.ExactNextAction);
            readback = SetDelimitedValue(readback, ReadbackKeys.ActiveProofEdgeId, session.ActiveProofEdgeId);
            readback = SetDelimitedValue(readback, ReadbackKeys.ActiveProofCount, "1");
            readback = SetDelimitedValue(readback, ReadbackKeys.ActiveProofEdges, session.ActiveProofEdges);
            readback = SetDelimitedValue(readback, ReadbackKeys.ParallelProofCapacityRemaining, session.ParallelProofCapacityRemaining.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ParallelProofBlocker, session.ParallelProofBlocker);
            readback = SetDelimitedValue(readback, ReadbackKeys.NextParallelEdge, session.NextParallelEdge);
            readback = SetDelimitedValue(readback, ReadbackKeys.CorrelationCapState, session.CorrelationCapState);
            readback = SetDelimitedValue(readback, ReadbackKeys.FamilyCapState, session.FamilyCapState);
            readback = SetDelimitedValue(readback, ReadbackKeys.PromotionOosVerdict, session.PromotionOosVerdict);
            readback = SetDelimitedValue(readback, ReadbackKeys.ExpectedNetAtPromotion, session.ExpectedNetAtPromotion.ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ExpectedNetAtSubmit, session.ExpectedNetAtSubmit.ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.CurrentUnrealizedNet, session.CurrentUnrealizedNet.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.RealizedVsExpected, session.RealizedVsExpected.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.EntryQualityVerdict, SafeText(session.FillQualityVerdict, "ENTRY_QUALITY_NOT_PROVEN"));            readback = SetDelimitedValue(readback, ReadbackKeys.Mfe, session.Mfe.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.Mae, session.Mae.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.HoldingSeconds, session.HoldingSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofMonitorState, SafeText(session.ProofMonitorState, hasPendingEntryOrder && !hasHydratedExchangeProof ? "PROOF_MONITOR_FAST_LANE_ENTRY_ORDER" : "PROOF_MONITOR_FAST_LANE_ACTIVE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofMonitorOwner, SafeText(session.ProofMonitorOwner, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofMonitorApiCode, SafeText(session.ProofMonitorApiCode, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofMonitorApiMessage, SafeText(session.ProofMonitorApiMessage, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofMonitorLastSuccessUtc, SafeText(session.ProofMonitorLastSuccessUtc, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofMonitorLastSuccessAgeSec, session.ProofMonitorLastSuccessAgeSec.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofMonitorRetryAfterUtc, SafeText(session.ProofMonitorRetryAfterUtc, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofMonitorPositionSafety, SafeText(session.ProofMonitorPositionSafety, hasPendingEntryOrder && !hasHydratedExchangeProof ? "ENTRY_ORDER_PENDING" : "POSITION_SAFETY_KNOWN"));
            readback = SetDelimitedValue(readback, ReadbackKeys.SellOrderClassification, SafeText(session.SellOrderClassification, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofHealthState, SafeText(session.ProofHealthState, hasPendingEntryOrder && !hasHydratedExchangeProof ? "PROOF_HEALTH_OK_ENTRY_ORDER_OPEN" : "PROOF_HEALTH_OK_POSITION_OPEN"));
            readback = SetDelimitedValue(readback, ReadbackKeys.ExitEligibilityState, SafeText(session.ExitEligibilityState, hasPendingEntryOrder && !hasHydratedExchangeProof ? "ENTRY_ORDER_PENDING" : "POSITION_MONITORING"));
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
            session.SurvivorProductReadbackBundle = readback;
        }

    }
}
