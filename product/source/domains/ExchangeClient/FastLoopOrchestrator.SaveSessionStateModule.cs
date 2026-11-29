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
    /// The SaveSessionState module: 47 members, 2655 lines, 4 entry point(s).
    ///
    /// Gathered here 2026-08-19 from 3 partials. It was a module the whole time -- the largest set of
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

        private static void AlignClosedSessionOwnerWithExecutionTruth(ExecutionSessionState session)
        {
            if (session == null || session.ExecutionTruth == null || session.ExecutionTruth.ActiveCandidate == null)
                return;
            if (session.ActiveProofCount > 0 || session.ExchangeOpenPositionCount > 0)
                return;
            if (IsAccountRepairLifecycleDebt(session.ExchangeHistoryBlocker))
            {
                session.OwnerSymbol = "EXCHANGE_ACCOUNT";
                return;
            }
            string symbol = FirstNonNone(session.ExecutionTruth.ActiveCandidate.Symbol, "NONE").Trim().ToUpperInvariant();
            if (IsValidMakerRouteRotationSymbol(symbol))
                session.OwnerSymbol = symbol;
        }


        private static void ApplyPermanentAutonomyContract(ExecutionSessionState session)
        {
            if (session == null)
                return;
            if (session.ExchangeOpenPositionCount > 0)
            {
                if (TryRestoreKnownApexOpenPositionContractFromSessionSummary(session)
                    || HasKnownApexOpenPositionContract(session))
                {
                    ApplyOpenProofPrimaryTruth(session);
                    return;
                }
                string accountBlocker = BuildAccountWideExactBlocker(session);
                string accountNext = BuildAccountWideNextAction(accountBlocker);
                session.PermanentAutonomyState = "PERMANENT_AUTONOMY_BLOCKED_BY_EXACT_OWNER";
                session.PermanentAutonomyBlocker = accountBlocker;
                session.PermanentAutonomyNextAction = accountNext;
                session.PermanentAutonomyRecoveryOwner = accountBlocker;
                session.PermanentAutonomySafetySummary = "ACCOUNT_WIDE_OPEN_POSITIONS_BLOCK_NEW_PROOFS";
                if (string.IsNullOrWhiteSpace(session.PermanentAutonomyLastHealthyAtUtc))
                    session.PermanentAutonomyLastHealthyAtUtc = "NONE";
                session.SelfRun24hState = "MIGRATED_TO_PERMANENT_AUTONOMY";
                session.SelfRun24hBlocker = "MIGRATED_TO_PERMANENT_AUTONOMY";
                session.SelfRun24hNextAction = "MIGRATED_TO_PERMANENT_AUTONOMY";
                session.ParallelProofCapacityRemaining = 0;
                session.ParallelProofBlocker = accountBlocker;
                session.NextParallelEdge = "NONE";
                session.ActiveProofCount = 0;
                session.ActiveProofEdges = "NONE";
                session.ActiveProofEdgeId = "NONE";
                session.ProofOwnerEdgeId = "NONE";
                session.ProofOwnerSymbol = "NONE";
                session.ProofOwnerSide = "NONE";
                session.ProofOwnerHorizon = "NONE";
                session.ProofOwnerOrderId = "NONE";
                session.ProofOwnerStatus = "NONE";
                DemoteAccountWideHistoricalProofCompatibility(session, accountBlocker);
                string accountReadback = SafeText(session.SurvivorProductReadbackBundle, string.Empty);
                accountReadback = SetDelimitedValue(accountReadback, "permanent_autonomy_state", session.PermanentAutonomyState);
                accountReadback = SetDelimitedValue(accountReadback, "permanent_autonomy_blocker", session.PermanentAutonomyBlocker);
                accountReadback = SetDelimitedValue(accountReadback, "permanent_autonomy_next_action", session.PermanentAutonomyNextAction);
                accountReadback = SetDelimitedValue(accountReadback, "permanent_autonomy_recovery_owner", session.PermanentAutonomyRecoveryOwner);
                accountReadback = SetDelimitedValue(accountReadback, "permanent_autonomy_safety_summary", session.PermanentAutonomySafetySummary);
                accountReadback = SetDelimitedValue(accountReadback, "public_blocker", accountBlocker);
                accountReadback = SetDelimitedValue(accountReadback, "raw_blocker", accountBlocker);
                accountReadback = SetDelimitedValue(accountReadback, "public_next_action", accountNext);
                accountReadback = SetDelimitedValue(accountReadback, "target_next_action", accountNext);
                accountReadback = SetDelimitedValue(accountReadback, "mainnet_state", "LOCKED_NO_PROOF");
                accountReadback = SetDelimitedValue(accountReadback, "target", "EXCHANGE_POSITIONS_OPEN");
                accountReadback = SetDelimitedValue(accountReadback, "target_class", "Exchange Position");
                accountReadback = SetDelimitedValue(accountReadback, "testnet_state", "BLOCKED_EXCHANGE_POSITIONS");
                accountReadback = SetDelimitedValue(accountReadback, "ready_testnet_edge_count", "0");
                accountReadback = SetDelimitedValue(accountReadback, "testnet_edge_count", "0");
                accountReadback = SetDelimitedValue(accountReadback, "multi_edge_pool_top_testnet_edge", "NONE");
                accountReadback = SetDelimitedValue(accountReadback, "multi_edge_pool_top_oos_eligible_edge", "BLOCKED_BY_EXCHANGE_POSITIONS");
                accountReadback = SetDelimitedValue(accountReadback, "multi_edge_pool_top_oos_pass_edge", "BLOCKED_BY_EXCHANGE_POSITIONS");
                accountReadback = SetDelimitedValue(accountReadback, "best_overall_edge", "BLOCKED_BY_EXCHANGE_POSITIONS");
                accountReadback = SetDelimitedValue(accountReadback, "parallel_proof_blocker", accountBlocker);
                accountReadback = SetDelimitedValue(accountReadback, "parallel_proof_capacity_remaining", "0");
                accountReadback = SetDelimitedValue(accountReadback, "next_parallel_edge", "NONE");
                accountReadback = SetDelimitedValue(accountReadback, "active_proof_count", "0");
                accountReadback = SetDelimitedValue(accountReadback, "active_proof_edges", "NONE");
                accountReadback = SetDelimitedValue(accountReadback, "active_proof_edge_id", "NONE");
                accountReadback = SetDelimitedValue(accountReadback, "proof_owner_edge_id", "NONE");
                accountReadback = SetDelimitedValue(accountReadback, "proof_owner_symbol", "NONE");
                accountReadback = SetDelimitedValue(accountReadback, "proof_owner_side", "NONE");
                accountReadback = SetDelimitedValue(accountReadback, "proof_owner_horizon", "NONE");
                accountReadback = SetDelimitedValue(accountReadback, "proof_owner_order_id", "NONE");
                accountReadback = SetDelimitedValue(accountReadback, "proof_owner_status", "NONE");
                accountReadback = SetDelimitedValue(accountReadback, "entry_root_cause", SafeText(session.EntryRootCause, "API_REJECTED_CODED|EXCHANGE_POSITIONS_NOT_RECONCILED|ENTRY_QUALITY_NOT_PROVEN"));
                session.SurvivorProductReadbackBundle = accountReadback;
                return;
            }
            string autonomyReadback = SafeText(session.SurvivorProductReadbackBundle, string.Empty);
            string blocker = SafeText(session.ExactBlocker, "NONE");
            bool flatCanonicalMakerReady = session.ActiveProofCount <= 0
                && session.ExchangeOpenPositionCount <= 0
                && session.ExchangeOpenOrderCount <= 0
                && IsReadbackCanonicalTestnetReady(autonomyReadback);
            if (flatCanonicalMakerReady && IsFastMakerRouteMemoryBlocker(blocker))
            {
                session.ExactBlocker = "NONE";
                session.ExactNextAction = "RUN_CAPPED_PARALLEL_PROOF";
                session.ParallelProofBlocker = "NONE";
                blocker = "NONE";
            }
            bool staleExitRecovery = string.Equals(SafeText(session.ExitLifecycleState, "NONE"), "EXIT_ORDER_STALE_NOT_ACTIVE", StringComparison.OrdinalIgnoreCase);
            bool blocked = !staleExitRecovery && (!string.Equals(blocker, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(SafeText(session.ProofMonitorState, "NONE"), "PROOF_MONITOR_QUERY_FAILED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(SafeText(session.OpenOrderReconciliationState, "NONE"), "ORPHAN_ORDER_OWNER_UNKNOWN", StringComparison.OrdinalIgnoreCase)
                || string.Equals(SafeText(session.ProofHydrationState, "NONE"), "LOCAL_PROOF_STATE_NOT_RECONCILED", StringComparison.OrdinalIgnoreCase));
            bool active = string.Equals(session.SessionStatus, "POSITION_ACTIVE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(session.SessionStatus, "EXIT_PENDING", StringComparison.OrdinalIgnoreCase)
                || string.Equals(SafeText(session.ProofHydrationState, "NONE"), "PROOF_RUNNING_WITH_REAL_FILL", StringComparison.OrdinalIgnoreCase);
            string staleExitBlocker = FirstNonNone(session.ExitRepairBlocker, blocker, "EXIT_ORDER_STALE_NOT_ACTIVE");
            bool staleExitBlockedByRepairOwner = staleExitRecovery
                && !string.Equals(staleExitBlocker, "NONE", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(staleExitBlocker, "EXIT_ORDER_STALE_NOT_ACTIVE", StringComparison.OrdinalIgnoreCase);
            session.PermanentAutonomyState = staleExitRecovery ? (staleExitBlockedByRepairOwner ? "PERMANENT_AUTONOMY_BLOCKED_BY_EXACT_OWNER" : "PERMANENT_AUTONOMY_RECOVERING") : (blocked ? "PERMANENT_AUTONOMY_BLOCKED_BY_EXACT_OWNER" : (active ? "PERMANENT_AUTONOMY_RUNNING" : "PERMANENT_AUTONOMY_READY"));
            session.PermanentAutonomyBlocker = staleExitRecovery ? staleExitBlocker : (blocked ? FirstNonNone(blocker, SafeText(session.ProofMonitorState, "NONE"), "FIX_EXACT_BLOCKER") : "NONE");
            session.PermanentAutonomyNextAction = staleExitRecovery ? (staleExitBlockedByRepairOwner ? "FIX_EXACT_BLOCKER" : "REPAIR_STALE_EXIT_ORDER") : (blocked ? SafeText(session.ExactNextAction, "FIX_EXACT_BLOCKER") : SafeText(session.ExactNextAction, active ? "MONITOR_OPEN_POSITION" : "RUN_CAPPED_PARALLEL_PROOF"));
            session.PermanentAutonomyRecoveryOwner = staleExitRecovery ? (staleExitBlockedByRepairOwner ? staleExitBlocker : "PROOF_EXIT_LIFECYCLE") : (blocked ? FirstNonNone(blocker, SafeText(session.ProofMonitorOwner, "NONE"), "FIX_EXACT_BLOCKER") : "NONE");
            if (flatCanonicalMakerReady && !staleExitRecovery && !blocked)
            {
                session.PermanentAutonomyState = "PERMANENT_AUTONOMY_RUNNING";
                session.PermanentAutonomyBlocker = "NONE";
                session.PermanentAutonomyNextAction = "RUN_CAPPED_PARALLEL_PROOF";
                session.PermanentAutonomyRecoveryOwner = "NONE";
            }
            session.PermanentAutonomySafetySummary = "mainnet=LOCKED_NO_PROOF|proof_owner=" + SafeText(session.ProofOwnerEdgeId, "NONE") + "|exit=" + SafeText(session.ExitLifecycleState, "NONE") + "|monitor=" + SafeText(session.ProofMonitorState, "NONE");
            if (!blocked && !staleExitRecovery)
                session.PermanentAutonomyLastHealthyAtUtc = DateTime.UtcNow.ToString("O");
            else if (string.IsNullOrWhiteSpace(session.PermanentAutonomyLastHealthyAtUtc))
                session.PermanentAutonomyLastHealthyAtUtc = "NONE";
            session.SelfRun24hState = "MIGRATED_TO_PERMANENT_AUTONOMY";
            session.SelfRun24hBlocker = "MIGRATED_TO_PERMANENT_AUTONOMY";
            session.SelfRun24hNextAction = "MIGRATED_TO_PERMANENT_AUTONOMY";
            string readback = SafeText(session.SurvivorProductReadbackBundle, string.Empty);
            readback = SetDelimitedValue(readback, ReadbackKeys.PermanentAutonomyState, session.PermanentAutonomyState);
            readback = SetDelimitedValue(readback, ReadbackKeys.PermanentAutonomyBlocker, session.PermanentAutonomyBlocker);
            readback = SetDelimitedValue(readback, ReadbackKeys.PermanentAutonomyNextAction, session.PermanentAutonomyNextAction);
            readback = SetDelimitedValue(readback, ReadbackKeys.PermanentAutonomyLastHealthyAtUtc, session.PermanentAutonomyLastHealthyAtUtc);
            readback = SetDelimitedValue(readback, ReadbackKeys.PermanentAutonomyRecoveryOwner, session.PermanentAutonomyRecoveryOwner);
            readback = SetDelimitedValue(readback, ReadbackKeys.PermanentAutonomySafetySummary, session.PermanentAutonomySafetySummary);
            readback = SetDelimitedValue(readback, ReadbackKeys.PublicBlocker, session.PermanentAutonomyBlocker);
            readback = SetDelimitedValue(readback, ReadbackKeys.RawBlocker, session.PermanentAutonomyBlocker);
            readback = SetDelimitedValue(readback, ReadbackKeys.PublicNextAction, session.PermanentAutonomyNextAction);
            readback = SetDelimitedValue(readback, ReadbackKeys.TargetNextAction, session.PermanentAutonomyNextAction);
            session.SurvivorProductReadbackBundle = readback;
        }

        private static void ApplySystemStatePrimaryBlockerBeforeSave(CanonicalPaths paths, ExecutionSessionState session)
        {
            if (paths == null || session == null)
                return;
            try
            {
                string systemStatePath = Path.Combine(paths.RuntimeLiveRoot, "SYSTEM_STATE.json");
                if (!File.Exists(systemStatePath))
                    return;
                string systemState = File.ReadAllText(systemStatePath);
                string blocker = SafeText(ExtractJsonStringValue(systemState, "exact_blocker"), "NONE");
                if (!string.Equals(blocker, "NO_POLICY_ALLOWED_SUCCESSOR", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(blocker, "RUNTIME_POLICY_SYMBOL_SUPPRESSED", StringComparison.OrdinalIgnoreCase))
                    return;
                string next = SafeText(ExtractJsonStringValue(systemState, "current_next_action"), "FIX_EXACT_BLOCKER");
                if (string.Equals(next, "NONE", StringComparison.OrdinalIgnoreCase))
                    next = string.Equals(blocker, "NO_POLICY_ALLOWED_SUCCESSOR", StringComparison.OrdinalIgnoreCase)
                        ? "ROTATE_TO_NEXT_ALLOWED_MAKER_SYMBOL"
                        : "ROTATE_TO_POLICY_ALLOWED_SYMBOL";
                string readback = SafeText(session.SurvivorProductReadbackBundle, string.Empty);
                string currentTargetSymbol = FirstNonNone(
                    ExtractTerminalTargetSymbol(ExtractDelimitedValue(readback, ReadbackKeys.Target)),
                    ExtractTerminalTargetSymbol(ExtractDelimitedValue(readback, ReadbackKeys.ActiveTarget)),
                    SafeText(session.OwnerSymbol, "NONE"),
                    "NONE");
                if (string.Equals(blocker, "RUNTIME_POLICY_SYMBOL_SUPPRESSED", StringComparison.OrdinalIgnoreCase)
                    && !IsRuntimePolicyBlockedSymbol(currentTargetSymbol))
                    return;
                if (string.Equals(blocker, "NO_POLICY_ALLOWED_SUCCESSOR", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(BuildParallelPilotTargetsFromReadback(readback, ImmediateParallelMakerSlots), "NONE", StringComparison.OrdinalIgnoreCase))
                    return;
                readback = SetDelimitedValue(readback, ReadbackKeys.Target, "NONE");
                readback = SetDelimitedValue(readback, ReadbackKeys.TargetClass, "Blocked Candidate");
                readback = SetDelimitedValue(readback, ReadbackKeys.Symbol, "NONE");
                readback = SetDelimitedValue(readback, ReadbackKeys.TestnetState, "NO_EXECUTABLE_TESTNET_EDGE");
                readback = SetDelimitedValue(readback, ReadbackKeys.PublicBlocker, blocker);
                readback = SetDelimitedValue(readback, ReadbackKeys.RawBlocker, blocker);
                readback = SetDelimitedValue(readback, ReadbackKeys.PublicNextAction, next);
                readback = SetDelimitedValue(readback, ReadbackKeys.ReadyTestnetEdgeCount, "0");
                readback = SetDelimitedValue(readback, ReadbackKeys.TestnetEdgeCount, "0");
                readback = SetDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTestnetEdges, "0");
                readback = SetDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTopTestnetEdge, "NONE");
                readback = SetDelimitedValue(readback, ReadbackKeys.ParallelPilotTargets, "NONE");
                readback = SetDelimitedValue(readback, ReadbackKeys.FastMakerPrecheckState, "FAST_MAKER_PRECHECK_BLOCKED");
                readback = SetDelimitedValue(readback, ReadbackKeys.FastMakerPrecheckBlocker, blocker);
                readback = SetDelimitedValue(readback, ReadbackKeys.WhyNoTrade, blocker);
                session.SurvivorProductReadbackBundle = readback;
                session.OwnerSymbol = "NONE";
                session.NextParallelEdge = "NONE";
                session.ExactBlocker = blocker;
                session.ExactNextAction = next;
                session.ParallelProofBlocker = blocker;
            }
            catch
            {
            }
        }


        private static string BuildProofLearningNoLegalRejects(ExecutionSessionState session, string readback, string blocker)
        {
            string safeReadback = SafeText(readback, string.Empty);
            string current = SafeText(session == null ? null : session.OwnerSymbol, "NONE") + ":" + SafeText(blocker, "NONE");
            string policyTargets = FirstNonNone(ExtractDelimitedValue(safeReadback, "policy_allowed_targets_for_cycle"), "NONE");
            string topMtc = FirstNonNone(ExtractDelimitedValue(safeReadback, "top_10_by_mtc"), "NONE");
            string closest = FirstNonNone(ExtractDelimitedValue(safeReadback, "top_10_closest_to_testnet_edge"), "NONE");
            string currentEconomics = BuildNoLegalCurrentSummary(safeReadback);
            return "current=" + current
                + "~current_economics=" + TruncateFor(currentEconomics, 220)
                + "~policy_targets=" + TruncateFor(policyTargets, 180)
                + "~top_mtc=" + TruncateFor(topMtc, 180)
                + "~closest=" + TruncateFor(closest, 180);
        }

        private static string BuildSystemStateEconomicBlocker(CanonicalPaths paths)
        {
            if (paths == null)
                return "NONE";
            try
            {
                string systemStatePath = Path.Combine(paths.RuntimeLiveRoot, "SYSTEM_STATE.json");
                if (!File.Exists(systemStatePath))
                    return "NONE";
                string systemState = File.ReadAllText(systemStatePath);
                string blocker = FirstNonNone(
                    SafeText(ExtractJsonStringValue(systemState, "exact_blocker"), "NONE"),
                    SafeText(ExtractJsonStringValue(systemState, "current_blocker"), "NONE"),
                    "NONE");
                return IsNoExecutableEconomicBlocker(blocker) ? blocker : "NONE";
            }
            catch
            {
                return "NONE";
            }
        }

        private static void CompactExecutionTruthDtoForHotSession(ExecutionTruthDto dto)
        {
            if (dto == null)
                return;
            dto.NoEdgeExplainer = null;
            dto.PriceFeed = null;
            dto.Sizing = null;
            dto.Risk = null;
            dto.Leverage = null;
            dto.Scheduler = null;
            dto.CleanupStatus = null;
            dto.MainnetAutonomyPolicy = null;
            dto.CapitalGrowthGovernor = null;
            dto.SelfRun24h = null;
            if (dto.ActiveCandidate != null)
            {
                dto.ActiveCandidate.Oos = null;
                dto.ActiveCandidate.SideCourt = null;
                if (dto.ActiveCandidate.Cost != null)
                {
                    dto.ActiveCandidate.Cost.Top10ByMtc = "SIDECAR_COMPACTED";
                    dto.ActiveCandidate.Cost.Top10ByFullyLoadedNet = "SIDECAR_COMPACTED";
                    dto.ActiveCandidate.Cost.Top10LowestCost = "SIDECAR_COMPACTED";
                    dto.ActiveCandidate.Cost.Top10ClosestToEdge = "SIDECAR_COMPACTED";
                    dto.ActiveCandidate.Cost.Top10LowestRisk = "SIDECAR_COMPACTED";
                    dto.ActiveCandidate.Cost.Top10BestGrowth = "SIDECAR_COMPACTED";
                    dto.ActiveCandidate.Cost.ExpectedMoveByHorizon = "SIDECAR_COMPACTED";
                    dto.ActiveCandidate.Cost.CostByHorizon = "SIDECAR_COMPACTED";
                    dto.ActiveCandidate.Cost.MtcByHorizon = "SIDECAR_COMPACTED";
                }
            }
            if (dto.MultiEdgePool != null)
            {
                dto.MultiEdgePool.TopCandidates = "SIDECAR_COMPACTED";
                dto.MultiEdgePool.Edges = new List<EdgeDto>();
            }
        }

        private static void EnforceRuntimeRetentionCaps(CanonicalPaths paths)
        {
            if (paths == null || string.IsNullOrWhiteSpace(paths.RuntimeLiveRoot))
                return;
            CapJsonlFile(Path.Combine(paths.RuntimeLiveRoot, "live_economic_consequence_ledger.jsonl"), 210 * 1024, 220);
            CapJsonlFile(Path.Combine(paths.RuntimeLiveRoot, "SYSTEM_EVENTS.jsonl"), 180 * 1024, 220);
            CapJsonlFile(Path.Combine(paths.RuntimeLiveRoot, "live_order_ledger.jsonl"), 96 * 1024, 180);
            CapJsonlFile(Path.Combine(paths.RuntimeLiveRoot, "session_order_lifecycle_ledger.jsonl"), 96 * 1024, 180);
            SanitizeRuntimeTextFile(Path.Combine(paths.RuntimeLiveRoot, "execution_session_state.last_closed.json"));
        }

        private static void EnsureActiveSessionIdentity(ExecutionSessionState session)
        {
            if (session == null)
                return;
            bool active = string.Equals(session.SessionStatus, "ENTRY_PENDING", StringComparison.OrdinalIgnoreCase)
                || string.Equals(session.SessionStatus, "POSITION_ACTIVE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(session.SessionStatus, "EXIT_PENDING", StringComparison.OrdinalIgnoreCase);
            if (!active)
            {
                NormalizeClosedSessionCurrentOwner(session);
                return;
            }
            if (string.IsNullOrWhiteSpace(session.SessionId))
                session.SessionId = "P" + DateTime.UtcNow.Ticks.ToString("X");
            if (string.IsNullOrWhiteSpace(session.WaveId))
                session.WaveId = "wave-recovered-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmm");
            if (string.IsNullOrWhiteSpace(session.SessionStartedAtUtc))
                session.SessionStartedAtUtc = DateTime.UtcNow.ToString("O");
        }

        private static void EnsureMoneyPrinterAutonomyTruthBeforeSave(CanonicalPaths paths, ExecutionSessionState session)
        {
            if (session == null)
                return;
            string ledgerPath = paths == null || string.IsNullOrWhiteSpace(paths.RuntimeLiveRoot)
                ? string.Empty
                : Path.Combine(paths.RuntimeLiveRoot, EconomicLedgerFile);
            if (string.IsNullOrWhiteSpace(session.NearLegalEdgeTruth)
                || string.Equals(session.NearLegalEdgeTruth, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(session.NearLegalEdgeTruth, "UNKNOWN", StringComparison.OrdinalIgnoreCase))
                session.NearLegalEdgeTruth = BuildNearLegalEdgeTruthLine(session);
            if (string.IsNullOrWhiteSpace(session.MoneyPrinterReadinessTruth)
                || string.Equals(session.MoneyPrinterReadinessTruth, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(session.MoneyPrinterReadinessTruth, "UNKNOWN", StringComparison.OrdinalIgnoreCase))
                session.MoneyPrinterReadinessTruth = BuildMoneyPrinterReadinessTruthLine(paths, session, ledgerPath);
            if (string.IsNullOrWhiteSpace(session.MarketRadarBoard)
                || string.Equals(session.MarketRadarBoard, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(session.MarketRadarBoard, "UNKNOWN", StringComparison.OrdinalIgnoreCase))
                session.MarketRadarBoard = BuildMarketRadarBoardLine(session, ledgerPath, null);
            if (string.IsNullOrWhiteSpace(session.OosPassMtcProximityBoard)
                || string.Equals(session.OosPassMtcProximityBoard, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(session.OosPassMtcProximityBoard, "UNKNOWN", StringComparison.OrdinalIgnoreCase))
                session.OosPassMtcProximityBoard = BuildOosPassMtcProximityBoardLine(session);
            if (string.IsNullOrWhiteSpace(session.NearLegalCostUnlockBoard)
                || string.Equals(session.NearLegalCostUnlockBoard, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(session.NearLegalCostUnlockBoard, "UNKNOWN", StringComparison.OrdinalIgnoreCase))
                session.NearLegalCostUnlockBoard = BuildNearLegalCostUnlockBoardLine(session);
            if (string.IsNullOrWhiteSpace(session.LiquidityFirstOosMinerBoard)
                || string.Equals(session.LiquidityFirstOosMinerBoard, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(session.LiquidityFirstOosMinerBoard, "UNKNOWN", StringComparison.OrdinalIgnoreCase))
                session.LiquidityFirstOosMinerBoard = BuildLiquidityFirstOosMinerBoardLine(session, null);
            if (string.IsNullOrWhiteSpace(session.FalseNegativeProbationQueue)
                || string.Equals(session.FalseNegativeProbationQueue, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(session.FalseNegativeProbationQueue, "UNKNOWN", StringComparison.OrdinalIgnoreCase))
                session.FalseNegativeProbationQueue = BuildFalseNegativeProbationQueueLine(ledgerPath, session);
            if (string.IsNullOrWhiteSpace(session.EventTriggerBoard)
                || string.Equals(session.EventTriggerBoard, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(session.EventTriggerBoard, "UNKNOWN", StringComparison.OrdinalIgnoreCase))
                session.EventTriggerBoard = BuildEventTriggerBoardLine(session);
            if (string.IsNullOrWhiteSpace(session.EventStrengthQueueBoard)
                || string.Equals(session.EventStrengthQueueBoard, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(session.EventStrengthQueueBoard, "UNKNOWN", StringComparison.OrdinalIgnoreCase))
                session.EventStrengthQueueBoard = BuildEventStrengthQueueBoardLine(session);
            if (string.IsNullOrWhiteSpace(session.OosPassGapBoard)
                || string.Equals(session.OosPassGapBoard, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(session.OosPassGapBoard, "UNKNOWN", StringComparison.OrdinalIgnoreCase))
                session.OosPassGapBoard = BuildOosPassGapBoardLine(session);
            if (string.IsNullOrWhiteSpace(session.OosFailDistributionBoard)
                || string.Equals(session.OosFailDistributionBoard, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(session.OosFailDistributionBoard, "UNKNOWN", StringComparison.OrdinalIgnoreCase))
                session.OosFailDistributionBoard = BuildOosFailDistributionBoardLine(session);
            if (string.IsNullOrWhiteSpace(session.OosPassDryGateBoard)
                || string.Equals(session.OosPassDryGateBoard, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(session.OosPassDryGateBoard, "UNKNOWN", StringComparison.OrdinalIgnoreCase))
                session.OosPassDryGateBoard = BuildOosPassDryGateBoardLine(session);
            if (string.IsNullOrWhiteSpace(session.OosPassCardHydrationBoard)
                || string.Equals(session.OosPassCardHydrationBoard, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(session.OosPassCardHydrationBoard, "UNKNOWN", StringComparison.OrdinalIgnoreCase))
                session.OosPassCardHydrationBoard = BuildOosPassCardHydrationBoardLine(session);
            if (string.IsNullOrWhiteSpace(session.BlockerBackoffBoard)
                || string.Equals(session.BlockerBackoffBoard, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(session.BlockerBackoffBoard, "UNKNOWN", StringComparison.OrdinalIgnoreCase))
                session.BlockerBackoffBoard = BuildBlockerBackoffBoardLine(session);
            if (string.IsNullOrWhiteSpace(session.AdaptiveHorizonBoard)
                || string.Equals(session.AdaptiveHorizonBoard, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(session.AdaptiveHorizonBoard, "UNKNOWN", StringComparison.OrdinalIgnoreCase))
                session.AdaptiveHorizonBoard = BuildAdaptiveHorizonBoardLine(session);
            if (string.IsNullOrWhiteSpace(session.EvRankingBoard)
                || string.Equals(session.EvRankingBoard, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(session.EvRankingBoard, "UNKNOWN", StringComparison.OrdinalIgnoreCase))
                session.EvRankingBoard = BuildEvRankingBoardLine(session);
            if (string.IsNullOrWhiteSpace(session.ExpectedMoveRealityBoard)
                || string.Equals(session.ExpectedMoveRealityBoard, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(session.ExpectedMoveRealityBoard, "UNKNOWN", StringComparison.OrdinalIgnoreCase))
                session.ExpectedMoveRealityBoard = BuildExpectedMoveRealityBoardLine(session);
            if (string.IsNullOrWhiteSpace(session.OosNearPassQueue)
                || string.Equals(session.OosNearPassQueue, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(session.OosNearPassQueue, "UNKNOWN", StringComparison.OrdinalIgnoreCase))
                session.OosNearPassQueue = BuildOosNearPassQueueLine(session);
            if (string.IsNullOrWhiteSpace(session.OosNearPassRepairBoard)
                || string.Equals(session.OosNearPassRepairBoard, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(session.OosNearPassRepairBoard, "UNKNOWN", StringComparison.OrdinalIgnoreCase))
                session.OosNearPassRepairBoard = BuildOosNearPassRepairBoardLine(session);
            if (string.IsNullOrWhiteSpace(session.SideCourtExecutionQueue)
                || string.Equals(session.SideCourtExecutionQueue, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(session.SideCourtExecutionQueue, "UNKNOWN", StringComparison.OrdinalIgnoreCase))
                session.SideCourtExecutionQueue = BuildSideCourtExecutionQueueLine(session);
            if (string.IsNullOrWhiteSpace(session.CostCompressionWatchlist)
                || string.Equals(session.CostCompressionWatchlist, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(session.CostCompressionWatchlist, "UNKNOWN", StringComparison.OrdinalIgnoreCase))
                session.CostCompressionWatchlist = BuildCostCompressionWatchlistLine(session);
            if (string.IsNullOrWhiteSpace(session.OutcomeLearningBoard)
                || string.Equals(session.OutcomeLearningBoard, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(session.OutcomeLearningBoard, "UNKNOWN", StringComparison.OrdinalIgnoreCase))
                session.OutcomeLearningBoard = BuildOutcomeLearningBoardLine(ledgerPath);
            if (string.IsNullOrWhiteSpace(session.OosFailOutcomeAuditBoard)
                || string.Equals(session.OosFailOutcomeAuditBoard, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(session.OosFailOutcomeAuditBoard, "UNKNOWN", StringComparison.OrdinalIgnoreCase))
                session.OosFailOutcomeAuditBoard = BuildOosFailOutcomeAuditBoardLine(ledgerPath, session);
            string readback = SafeText(session.SurvivorProductReadbackBundle, string.Empty);
            readback = SetDelimitedValue(readback, ReadbackKeys.NearLegalEdgeTruth, session.NearLegalEdgeTruth);
            readback = SetDelimitedValue(readback, ReadbackKeys.MoneyPrinterReadinessTruth, session.MoneyPrinterReadinessTruth);
            readback = SetDelimitedValue(readback, ReadbackKeys.MarketRadarBoard, session.MarketRadarBoard);
            readback = SetDelimitedValue(readback, ReadbackKeys.OosPassMtcProximityBoard, session.OosPassMtcProximityBoard);
            readback = SetDelimitedValue(readback, ReadbackKeys.NearLegalCostUnlockBoard, session.NearLegalCostUnlockBoard);
            readback = SetDelimitedValue(readback, ReadbackKeys.LiquidityFirstOosMinerBoard, session.LiquidityFirstOosMinerBoard);
            readback = SetDelimitedValue(readback, ReadbackKeys.FalseNegativeProbationQueue, session.FalseNegativeProbationQueue);
            readback = SetDelimitedValue(readback, ReadbackKeys.ExpectedMoveRealityBoard, session.ExpectedMoveRealityBoard);
            readback = SetDelimitedValue(readback, ReadbackKeys.EventStrengthQueueBoard, session.EventStrengthQueueBoard);
            readback = SetDelimitedValue(readback, ReadbackKeys.OosNearPassQueue, session.OosNearPassQueue);
            readback = SetDelimitedValue(readback, ReadbackKeys.OosNearPassRepairBoard, session.OosNearPassRepairBoard);
            readback = SetDelimitedValue(readback, ReadbackKeys.SideCourtExecutionQueue, session.SideCourtExecutionQueue);
            readback = SetDelimitedValue(readback, ReadbackKeys.CostCompressionWatchlist, session.CostCompressionWatchlist);
            readback = SetDelimitedValue(readback, ReadbackKeys.EventTriggerBoard, session.EventTriggerBoard);
            readback = SetDelimitedValue(readback, ReadbackKeys.OosPassGapBoard, session.OosPassGapBoard);
            readback = SetDelimitedValue(readback, ReadbackKeys.OosFailDistributionBoard, session.OosFailDistributionBoard);
            readback = SetDelimitedValue(readback, ReadbackKeys.OosPassDryGateBoard, session.OosPassDryGateBoard);
            readback = SetDelimitedValue(readback, ReadbackKeys.OosPassCardHydrationBoard, session.OosPassCardHydrationBoard);
            readback = SetDelimitedValue(readback, ReadbackKeys.BlockerBackoffBoard, session.BlockerBackoffBoard);
            readback = SetDelimitedValue(readback, ReadbackKeys.AdaptiveHorizonBoard, session.AdaptiveHorizonBoard);
            readback = SetDelimitedValue(readback, ReadbackKeys.EvRankingBoard, session.EvRankingBoard);
            readback = SetDelimitedValue(readback, ReadbackKeys.OutcomeLearningBoard, session.OutcomeLearningBoard);
            readback = SetDelimitedValue(readback, ReadbackKeys.OosFailOutcomeAuditBoard, session.OosFailOutcomeAuditBoard);
            session.SurvivorProductReadbackBundle = readback;
        }


        private static bool HasFastMakerPrecheckPassedPositiveEconomics(ExecutionSessionState session)
        {
            if (session == null)
                return false;
            string readback = SafeText(session.SurvivorProductReadbackBundle, string.Empty);
            if (HasExplicitNoTradeCourtVerdict(session, readback))
                return false;
            string routeProof = SafeText(session.RouteProofBundle, string.Empty);
            bool fastPass = string.Equals(ExtractDelimitedValue(readback, ReadbackKeys.FastMakerPrecheckState), "FAST_MAKER_PRECHECK_PASS", StringComparison.OrdinalIgnoreCase)
                || string.Equals(ExtractDelimitedValue(routeProof, "fast_maker_precheck_state"), "FAST_MAKER_PRECHECK_PASS", StringComparison.OrdinalIgnoreCase)
                || string.Equals(SafeText(session.EntryMakerResult, "NONE"), "FAST_MAKER_PRECHECK_PASS", StringComparison.OrdinalIgnoreCase);
            if (!fastPass)
                return false;
            decimal requiredSessionNet = Math.Max(Math.Max(0m, session.FullyLoadedSafetyMarginUsdt), MinFastMakerPrecheckNetUsdt);
            if (session.ExpectedNetAtSubmit < 0m
                || session.ExpectedFullyLoadedPnlUsdt < 0m
                || session.TradeProofExpectedFullyLoadedPnlUsdt < 0m
                || session.LongMakerExpectedNetUsdt < 0m)
                return false;
            if ((session.ExpectedNetAtSubmit > 0m && session.ExpectedNetAtSubmit < requiredSessionNet)
                || (session.ExpectedFullyLoadedPnlUsdt > 0m && session.ExpectedFullyLoadedPnlUsdt < requiredSessionNet)
                || (session.TradeProofExpectedFullyLoadedPnlUsdt > 0m && session.TradeProofExpectedFullyLoadedPnlUsdt < requiredSessionNet)
                || (session.LongMakerExpectedNetUsdt > 0m && session.LongMakerExpectedNetUsdt < requiredSessionNet))
                return false;
            string fastBlocker = FirstNonNone(
                ExtractDelimitedValue(readback, ReadbackKeys.FastMakerPrecheckBlocker),
                ExtractDelimitedValue(routeProof, "fast_maker_precheck_blocker"),
                "NONE");
            if (!string.Equals(fastBlocker, "NONE", StringComparison.OrdinalIgnoreCase))
                return false;
            decimal mtc = FirstNonZeroDecimal(
                ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.MoveToCostRatio), 0m),
                ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.CapitalGrowthCandidateMtc), 0m));
            decimal required = FirstNonZeroDecimal(
                ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.MoveToCostRequired), 0m),
                ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.CapitalGrowthRequiredMtc), MinFullyLoadedMoveToCostRatio));
            if (required < MinFullyLoadedMoveToCostRatio)
                required = MinFullyLoadedMoveToCostRatio;
            decimal net = Math.Max(
                ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.FullyLoadedNet), 0m),
                ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.MakerExpectedNet), 0m));
            return mtc >= required && net > 0m;
        }


        private static void NormalizeCanonicalExecutionOwnerBeforeSave(ExecutionSessionState session)
        {
            if (session == null)
                return;
            string readback = SafeText(session.SurvivorProductReadbackBundle, string.Empty);
            string target = ExtractDelimitedValue(readback, ReadbackKeys.Target);
            string targetSymbol = NormalizeMakerRouteSymbol(BuildSymbolFromTarget(target));
            bool noActiveProof = session.ActiveProofCount <= 0
                && string.Equals(SafeText(session.ProofOwnerEdgeId, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(SafeText(session.SessionStatus, "NONE"), "POSITION_ACTIVE", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(SafeText(session.SessionStatus, "NONE"), "EXIT_PENDING", StringComparison.OrdinalIgnoreCase)
                && session.ExchangeOpenPositionCount <= 0;
            bool fastPilotTarget = string.Equals(ExtractDelimitedValue(readback, ReadbackKeys.TargetClass), "Fast Maker Pilot", StringComparison.OrdinalIgnoreCase)
                || string.Equals(ExtractDelimitedValue(readback, ReadbackKeys.PublicNextAction), "RUN_FAST_MAKER_TESTNET_PILOT", StringComparison.OrdinalIgnoreCase)
                || string.Equals(ExtractDelimitedValue(readback, ReadbackKeys.FastMakerPrecheckState), "FAST_MAKER_PRECHECK_PASS", StringComparison.OrdinalIgnoreCase);
            if (noActiveProof && fastPilotTarget && IsValidMakerRouteRotationSymbol(targetSymbol))
            {
                session.OwnerSymbol = targetSymbol;
                string routeBundle = SafeText(session.RouteProofBundle, string.Empty);
                if (!string.IsNullOrWhiteSpace(routeBundle))
                {
                    routeBundle = SetDelimitedValue(routeBundle, "owner", targetSymbol);
                    routeBundle = SetDelimitedValue(routeBundle, "symbol", targetSymbol);
                    session.RouteProofBundle = routeBundle;
                }
            }
            string owner = NormalizeMakerRouteSymbol(session.OwnerSymbol);
            if (IsValidMakerRouteRotationSymbol(owner)
                || string.Equals(owner, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(owner, "EXCHANGE_ACCOUNT", StringComparison.OrdinalIgnoreCase))
                session.OwnerSymbol = owner;
            string lastOpen = NormalizeMakerRouteSymbol(session.LastOpenSymbol);
            if (IsValidMakerRouteRotationSymbol(lastOpen) || string.Equals(lastOpen, "NONE", StringComparison.OrdinalIgnoreCase))
                session.LastOpenSymbol = lastOpen;
        }

        private static void NormalizeCanonicalProofOwnerBeforeSave(ExecutionSessionState session)
        {
            if (session == null)
                return;
            if (DemotePhantomActiveProofWithoutExchangeEvidence(session))
                return;
            if (IsTerminalEvaluatedProof(session, false))
            {
                ApplyTerminalEvaluatedProofContract(session);
                return;
            }
            if (session.ExchangeOpenPositionCount > 0 && session.ActiveProofCount <= 0)
            {
                if (TryRestoreKnownApexOpenPositionContractFromSessionSummary(session)
                    || HasKnownApexOpenPositionContract(session))
                    return;
                session.ActiveProofEdges = "NONE";
                session.ActiveProofEdgeId = "NONE";
                session.ProofOwnerEdgeId = "NONE";
                session.ProofOwnerSymbol = "NONE";
                session.ProofOwnerSide = "NONE";
                session.ProofOwnerHorizon = "NONE";
                session.ProofOwnerOrderId = "NONE";
                session.ProofOwnerEntryOrderId = "NONE";
                session.ProofOwnerPositionAmt = 0m;
                session.ProofOwnerEntryPrice = 0m;
                session.ProofOwnerMarkPrice = 0m;
                session.ProofOwnerStatus = "NONE";
                return;
            }

            string edgeId = FirstNonNone(session.ProofOwnerEdgeId, session.ActiveProofEdgeId, BuildActiveProofEdgeId(session, SafeText(session.SurvivorProductReadbackBundle, string.Empty)), "NONE");
            long proofOwnerOrderId = ParseLong(SafeText(session.ProofOwnerOrderId, "0"), 0L);
            bool hasActiveProof = session.TradeProofOpenOrderId > 0L
                || proofOwnerOrderId > 0L
                || !string.Equals(edgeId, "NONE", StringComparison.OrdinalIgnoreCase);
            if (!hasActiveProof)
                return;

            string[] parts = edgeId.Split(new[] { '_' }, StringSplitOptions.RemoveEmptyEntries);
            string symbol = parts.Length > 0 ? parts[0] : FirstNonNone(session.ProofOwnerSymbol, session.OwnerSymbol, "NONE");
            string side = parts.Length > 1 ? parts[1] : FirstNonNone(session.ProofOwnerSide, session.FinalSideDecision, "LONG");
            string horizon = parts.Length > 2 ? parts[2] : FirstNonNone(session.ProofOwnerHorizon, ExecutionParams.GetFallbackHorizonLabel());
            if (string.Equals(symbol, "NONE", StringComparison.OrdinalIgnoreCase))
                return;

            session.ProofOwnerEdgeId = edgeId;
            session.ActiveProofEdgeId = edgeId;
            session.ProofOwnerSymbol = symbol;
            session.ProofOwnerSide = side;
            session.ProofOwnerHorizon = horizon;
            session.OwnerSymbol = symbol;
            session.LastOpenSymbol = symbol;
            if (proofOwnerOrderId <= 0L)
            {
                proofOwnerOrderId = session.TradeProofOpenOrderId > 0L ? session.TradeProofOpenOrderId : session.BuyOrderId;
                session.ProofOwnerOrderId = proofOwnerOrderId.ToString(System.Globalization.CultureInfo.InvariantCulture);
            }
            if (session.EntryOrderId <= 0L)
                session.EntryOrderId = proofOwnerOrderId;
            if (session.TradeProofOpenOrderId <= 0L)
                session.TradeProofOpenOrderId = proofOwnerOrderId;

            bool unresolved = string.Equals(session.ProofHydrationState, "LOCAL_PROOF_STATE_NOT_RECONCILED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(session.ExitLifecycleState, "EXIT_ORDER_STALE_NOT_ACTIVE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(session.ProofMonitorState, "PROOF_MONITOR_QUERY_FAILED", StringComparison.OrdinalIgnoreCase);
            if (unresolved)
            {
                session.SessionStatus = "BLOCKED_ON_ONE_EXACT_OWNER";
                session.ExchangeReconciliationState = "LOCAL_PROOF_STATE_NOT_RECONCILED";
                session.ProofHydrationState = "LOCAL_PROOF_STATE_NOT_RECONCILED";
                session.ExitLifecycleState = "EXIT_ORDER_STALE_NOT_ACTIVE";
                session.SellOrderClassification = "EXIT_ORDER_STALE_NOT_ACTIVE";
                session.ProofLifecycleHealth = "PROOF_LIFECYCLE_REPAIR_REQUIRED";
                session.ProofHealthState = "PROOF_LIFECYCLE_REPAIR_REQUIRED";
                session.ProofMonitorQueryHealth = "PROOF_MONITOR_QUERY_FAILED";
                session.ExactBlocker = FirstNonNone(session.ProofMonitorOwner, session.ExitRepairBlocker, session.ExactBlocker, "EXIT_ORDER_QUERY_FAILED");
                session.ExactNextAction = "FIX_EXACT_BLOCKER";
                session.ParallelProofCapacityRemaining = 0;
                session.ParallelProofBlocker = "ACTIVE_PROOF_EXIT_REPAIR_REQUIRED";
                session.NextParallelEdge = "NONE";
                session.ActiveProofCount = 1;
                session.ActiveProofEdges = edgeId;
            }
            else
            {
                session.ActiveProofCount = Math.Max(1, session.ActiveProofCount);
                session.ActiveProofEdges = edgeId;
                int maxSlots = Apex.Domains.ExchangeClient.LocalL2BookMirror.Instance.MaxParallelSlots;
                if (maxSlots <= 0) maxSlots = 3;
                int remaining = Math.Max(0, maxSlots - session.ActiveProofCount);
                if (remaining > 0)
                {
                    session.ParallelProofCapacityRemaining = remaining;
                    session.ParallelProofBlocker = "NONE";
                    session.NextParallelEdge = "NONE";
                    session.ExactBlocker = "NONE";
                    session.ExactNextAction = "RUN_TRUE_PARALLEL_MAKER_SLOT";
                }
                else
                {
                    session.ParallelProofCapacityRemaining = 0;
                    session.ParallelProofBlocker = "ACTIVE_PROOF_POSITION_OPEN";
                    session.NextParallelEdge = "NONE";
                    session.ExactBlocker = "ACTIVE_PROOF_POSITION_OPEN";
                    session.ExactNextAction = "MONITOR_OPEN_POSITION";
                }
            }

            string readback = SafeText(session.SurvivorProductReadbackBundle, string.Empty);
            readback = SetDelimitedValue(readback, ReadbackKeys.Target, symbol + " " + side + " " + horizon);
            readback = SetDelimitedValue(readback, ReadbackKeys.TargetClass, "Active Proof");
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofOwnerEdgeId, edgeId);
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofOwnerSymbol, symbol);
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofOwnerSide, side);
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofOwnerHorizon, horizon);
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofOwnerOrderId, SafeText(session.ProofOwnerOrderId, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.ReadyTestnetEdgeCount, "0");
            readback = SetDelimitedValue(readback, ReadbackKeys.TestnetEdgeCount, "0");
            readback = SetDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTestnetEdges, "0");
            readback = SetDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTopTestnetEdge, "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.ParallelProofCapacityRemaining, session.ParallelProofCapacityRemaining.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ParallelProofBlocker, SafeText(session.ParallelProofBlocker, "ACTIVE_PROOF_EXIT_REPAIR_REQUIRED"));
            readback = SetDelimitedValue(readback, ReadbackKeys.NextParallelEdge, "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.PublicBlocker, SafeText(session.ExactBlocker, "EXIT_ORDER_QUERY_FAILED"));
            readback = SetDelimitedValue(readback, ReadbackKeys.RawBlocker, SafeText(session.ExactBlocker, "EXIT_ORDER_QUERY_FAILED"));
            readback = SetDelimitedValue(readback, ReadbackKeys.PublicNextAction, SafeText(session.ExactNextAction, "FIX_EXACT_BLOCKER"));
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofScoreDelta, session.ProofScoreDelta.ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ConfidenceDelta, session.ConfidenceDelta.ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.RiskDelta, session.RiskDelta.ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.FamilyStatus, SafeText(session.FamilyStatus, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.NextFamilyAction, SafeText(session.NextFamilyAction, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.AllocationChange, SafeText(session.AllocationChange, "NONE"));
            session.SurvivorProductReadbackBundle = SanitizeHotSessionLegacyPublicText(readback);
            session.TradeProofBundle = SanitizeHotSessionLegacyPublicText(BuildTradeProofBundle(session));
            SanitizeHotSessionLegacyFields(session);
        }

        private static void NormalizeClosedSessionCurrentOwner(ExecutionSessionState session)
        {
            if (session == null)
                return;
            if (session.ActiveProofCount > 0 || session.ExchangeOpenPositionCount > 0)
                return;
            if (IsAccountRepairLifecycleDebt(session.ExchangeHistoryBlocker))
            {
                session.OwnerSymbol = "EXCHANGE_ACCOUNT";
                return;
            }
            string readback = SafeText(session.SurvivorProductReadbackBundle, string.Empty);
            string currentEdge = ResolveCanonicalCurrentEdgeRow(readback);
            string currentTarget = BuildTargetFromEdgeRow(currentEdge);
            string currentSymbol = BuildSymbolFromTarget(currentTarget);
            if (IsValidMakerRouteRotationSymbol(currentSymbol))
                session.OwnerSymbol = currentSymbol;
        }

        private static void NormalizeHydratedOpenProofBeforeSave(ExecutionSessionState session)
        {
            if (session == null)
                return;
            bool hasHydratedExchangeProof = (session.TradeProofOpenOrderId > 0L || session.BuyOrderId > 0L)
                && string.Equals(session.ExchangeOrderStatus, "FILLED", StringComparison.OrdinalIgnoreCase)
                && session.ExchangePositionAmt != 0m
                && session.ExchangeFillPrice > 0m
                && session.ExchangeFilledQty > 0m;
            if (!hasHydratedExchangeProof)
                return;
            if (session.BuyOrderId <= 0L)
                session.BuyOrderId = session.TradeProofOpenOrderId;
            if (string.IsNullOrWhiteSpace(session.BuyStatus))
                session.BuyStatus = "FILLED";
            if (session.BuyExecutedQty <= 0m)
                session.BuyExecutedQty = session.ExchangeFilledQty;
            if (session.BuyAvgPrice <= 0m)
                session.BuyAvgPrice = session.ExchangeFillPrice;
            if (string.IsNullOrWhiteSpace(session.BuyFilledAtUtc))
                session.BuyFilledAtUtc = DateTime.UtcNow.ToString("O");
            if (string.IsNullOrWhiteSpace(session.BuyPlacedAtUtc))
                session.BuyPlacedAtUtc = session.BuyFilledAtUtc;
            if (string.Equals(session.SessionStatus, "DENIED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(session.SessionStatus, "BLOCKED_ON_ONE_EXACT_OWNER", StringComparison.OrdinalIgnoreCase)
                || string.Equals(session.SessionStatus, "DRY_RUN_ACKNOWLEDGED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(session.SessionStatus, "ENTRY_PENDING", StringComparison.OrdinalIgnoreCase)
                || string.Equals(session.SessionStatus, "NOT_STARTED", StringComparison.OrdinalIgnoreCase))
                session.SessionStatus = "POSITION_ACTIVE";
            session.ExchangeReconciliationState = "PROOF_RUNNING_WITH_REAL_FILL";
            if (string.IsNullOrWhiteSpace(session.OpenOrderReconciliationState))
                session.OpenOrderReconciliationState = session.ExchangeOpenOrderCount > 0 ? "OPEN_ORDER_RECONCILED_TO_ACTIVE_PROOF" : "NO_OPEN_ORDER";
            session.ProofHydrationState = "PROOF_RUNNING_WITH_REAL_FILL";
            bool hasPosition = string.Equals(session.SessionStatus, "POSITION_ACTIVE", StringComparison.OrdinalIgnoreCase) || session.ExchangePositionAmt != 0m;
            if (string.IsNullOrWhiteSpace(session.SellOrderClassification))
                session.SellOrderClassification = session.SellOrderId > 0L ? "EXIT_ORDER_QUERY_BLOCKED" : "NONE";
            bool staleExitReference = string.Equals(session.SellOrderClassification, "EXIT_ORDER_STALE_NOT_ACTIVE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(session.ExitLifecycleState, "EXIT_ORDER_STALE_NOT_ACTIVE", StringComparison.OrdinalIgnoreCase)
                || (hasPosition && IsExitRuleTriggered(session) && session.StaleExitOrderId > 0L && session.ActiveExitOrderId <= 0L && session.SellOrderId <= 0L);
            if (staleExitReference)
            {
                session.SellOrderClassification = "EXIT_ORDER_STALE_NOT_ACTIVE";
                if (session.StaleExitOrderId <= 0L && session.SellOrderId > 0L)
                    session.StaleExitOrderId = session.SellOrderId;
                if (session.ActiveExitOrderId <= 0L)
                {
                    session.ActiveExitOrderStatus = "NONE";
                    session.SellOrderId = 0L;
                    session.SellClientOrderId = string.Empty;
                    session.SellStatus = "STALE_NOT_ACTIVE";
                    session.SellExecutedQty = 0m;
                    session.SellAvgPrice = 0m;
                    session.SellQuoteQty = 0m;
                }
            }
            if (string.IsNullOrWhiteSpace(session.ProofMonitorState))
                session.ProofMonitorState = "PROOF_MONITOR_FAST_LANE_ACTIVE";
            if (staleExitReference)
            {
                session.ExitLifecycleState = "EXIT_ORDER_STALE_NOT_ACTIVE";
                session.ExactBlocker = "EXIT_ORDER_STALE_NOT_ACTIVE";
                session.ExactNextAction = "REPAIR_STALE_EXIT_ORDER";
                session.ProofLifecycleHealth = "PROOF_LIFECYCLE_REPAIR_REQUIRED";
                session.ProofHealthState = "PROOF_LIFECYCLE_REPAIR_REQUIRED";
            }
            else
            {
                session.ExactBlocker = "NONE";
                session.ExactNextAction = "MONITOR_OPEN_POSITION";
            }
        }

        private static void NormalizeMakerRouteCompatibilityBeforeSave(ExecutionSessionState session)
        {
            if (session == null)
                return;

            string readback = SafeText(session.SurvivorProductReadbackBundle, string.Empty);
            string blocker = FirstNonNone(
                session.ExactBlocker,
                session.PermanentAutonomyBlocker,
                ExtractDelimitedValue(readback, ReadbackKeys.RouteSelectionBlocker),
                ExtractDelimitedValue(readback, ReadbackKeys.FeeRouteBlocker),
                "NONE");

            bool makerFillBlocked = blocker.IndexOf("MAKER_FILL", StringComparison.OrdinalIgnoreCase) >= 0;
            if (!makerFillBlocked)
                return;
            bool flatCanonicalMakerReady = session.ActiveProofCount <= 0
                && session.ExchangeOpenPositionCount <= 0
                && session.ExchangeOpenOrderCount <= 0
                && IsReadbackCanonicalTestnetReady(readback);
            if (flatCanonicalMakerReady)
            {
                session.ExactBlocker = "NONE";
                session.ExactNextAction = "RUN_CAPPED_PARALLEL_PROOF";
                session.PermanentAutonomyState = "PERMANENT_AUTONOMY_RUNNING";
                session.PermanentAutonomyBlocker = "NONE";
                session.PermanentAutonomyNextAction = "RUN_CAPPED_PARALLEL_PROOF";
                session.ParallelProofBlocker = "NONE";
                readback = SetDelimitedValue(readback, ReadbackKeys.PermanentAutonomyState, session.PermanentAutonomyState);
                readback = SetDelimitedValue(readback, ReadbackKeys.PermanentAutonomyBlocker, "NONE");
                readback = SetDelimitedValue(readback, ReadbackKeys.PermanentAutonomyNextAction, "RUN_CAPPED_PARALLEL_PROOF");
                readback = SetDelimitedValue(readback, ReadbackKeys.ParallelProofBlocker, "NONE");
                readback = SetDelimitedValue(readback, ReadbackKeys.RouteSelectionBlocker, "NONE");
                readback = SetDelimitedValue(readback, ReadbackKeys.FeeRouteBlocker, "NONE");
                session.SurvivorProductReadbackBundle = readback;
                return;
            }

            session.MakerFillProbability = 0m;
            session.MakerFillRealityVerdict = blocker;
            session.MakerAdmissionBlocker = blocker;
            if (string.IsNullOrWhiteSpace(session.MakerAdmissionVerdict)
                || string.Equals(session.MakerAdmissionVerdict, "MAKER_FULLY_LOADED_ENTRY_ADMITTED", StringComparison.OrdinalIgnoreCase))
                session.MakerAdmissionVerdict = "MAKER_ROUTE_PROOF_NOT_ADMITTED";

            readback = SetDelimitedValue(readback, ReadbackKeys.MakerFillProbability, "UNPROVEN");
            readback = SetDelimitedValue(readback, ReadbackKeys.RouteSelectionBlocker, blocker);
            readback = SetDelimitedValue(readback, ReadbackKeys.FeeRouteBlocker, blocker);
            session.SurvivorProductReadbackBundle = readback;
        }

        private static void NormalizeNoExecutableEconomicReadinessBeforeSave(CanonicalPaths paths, ExecutionSessionState session)
        {
            if (session == null)
                return;
            if (session.ActiveProofCount > 0
                || session.ExchangeOpenPositionCount > 0
                || session.ExchangeOpenOrderCount > 0)
                return;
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
            string readbackBlocker = FirstNonNone(
                IsNoExecutableEconomicBlocker(ExtractDelimitedValue(readback, ReadbackKeys.PublicBlocker)) ? ExtractDelimitedValue(readback, ReadbackKeys.PublicBlocker) : null,
                IsNoExecutableEconomicBlocker(ExtractDelimitedValue(readback, ReadbackKeys.RawBlocker)) ? ExtractDelimitedValue(readback, ReadbackKeys.RawBlocker) : null,
                IsNoExecutableEconomicBlocker(ExtractDelimitedValue(readback, ReadbackKeys.ParallelProofBlocker)) ? ExtractDelimitedValue(readback, ReadbackKeys.ParallelProofBlocker) : null,
                IsNoExecutableEconomicBlocker(ExtractDelimitedValue(readback, ReadbackKeys.PermanentAutonomyBlocker)) ? ExtractDelimitedValue(readback, ReadbackKeys.PermanentAutonomyBlocker) : null,
                "NONE");
            string sessionBlocker = FirstNonNone(
                IsNoExecutableEconomicBlocker(session.ExactBlocker) ? session.ExactBlocker : null,
                IsNoExecutableEconomicBlocker(session.PermanentAutonomyBlocker) ? session.PermanentAutonomyBlocker : null,
                IsNoExecutableEconomicBlocker(session.CostGrossGateVerdict) ? session.CostGrossGateVerdict : null,
                IsNoExecutableEconomicBlocker(session.FullyLoadedAdmissionVerdict) ? session.FullyLoadedAdmissionVerdict : null,
                IsNoExecutableEconomicBlocker(session.MakerAdmissionVerdict) ? session.MakerAdmissionVerdict : null,
                IsNoExecutableEconomicBlocker(session.SideSelectionVerdict) ? session.SideSelectionVerdict : null,
                "NONE");
            bool fastMakerPositive = HasFastMakerPrecheckPassedPositiveEconomics(session);
            string preexistingBlocker = FirstNonNone(sessionBlocker, readbackBlocker, "NONE");
            if (fastMakerPositive && !IsNoExecutableEconomicBlocker(preexistingBlocker))
                return;
            string blocker = FirstNonNone(
                sessionBlocker,
                readbackBlocker,
                BuildSystemStateEconomicBlocker(paths),
                "NONE");
            if (!IsNoExecutableEconomicBlocker(blocker))
                return;
            bool proofLearningRotatable = IsProofLearningRotatableBlocker(blocker);
            bool alreadyNoLegal = string.Equals(blocker, "NO_LEGAL_TESTNET_PROOF_SLOT", StringComparison.OrdinalIgnoreCase);
            bool proofLearningNoLegal = proofLearningRotatable || alreadyNoLegal;
            string effectiveBlocker = proofLearningNoLegal ? ResolveNoLegalProofLearningPreciseBlocker(readback, blocker, BuildProofLearningNoLegalRejects(session, readback, blocker)) : blocker;
            string effectiveNextAction = proofLearningNoLegal ? BuildCanonicalDecisionCardBlockerNextAction(effectiveBlocker, ExtractDelimitedValue(readback, ReadbackKeys.Horizon)) : "FIX_EXACT_BLOCKER";
            ApplyNoExecutableEntryBlocker(session, effectiveBlocker, effectiveNextAction);
            if (proofLearningNoLegal)
                readback = BuildNoLegalProofLearningSlotReadback(readback, SafeText(session.OwnerSymbol, "NONE"), blocker, BuildProofLearningNoLegalRejects(session, readback, blocker));
            readback = SetDelimitedValue(readback, ReadbackKeys.ReadyTestnetEdgeCount, "0");
            readback = SetDelimitedValue(readback, ReadbackKeys.TestnetEdgeCount, "0");
            readback = SetDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTestnetEdges, "0");
            readback = SetDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTopTestnetEdge, "NONE");
            if (!IsPreciseProofSlotBlocker(effectiveBlocker))
                readback = SetDelimitedValue(readback, ReadbackKeys.ParallelProofCapacityRemaining, "0");
            readback = SetDelimitedValue(readback, ReadbackKeys.ExecutableParallelRemaining, "0");
            readback = SetDelimitedValue(readback, ReadbackKeys.ParallelPilotTargets, "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.NextParallelEdge, "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.ParallelProofBlocker, effectiveBlocker);
            readback = SetDelimitedValue(readback, ReadbackKeys.PublicBlocker, effectiveBlocker);
            readback = SetDelimitedValue(readback, ReadbackKeys.RawBlocker, effectiveBlocker);
            readback = SetDelimitedValue(readback, ReadbackKeys.PublicNextAction, effectiveNextAction);
            readback = SetDelimitedValue(readback, ReadbackKeys.TargetNextAction, effectiveNextAction);
            readback = SetDelimitedValue(readback, ReadbackKeys.TargetClass, "Blocked Candidate");
            readback = SetDelimitedValue(readback, ReadbackKeys.TestnetState, "NO_EXECUTABLE_TESTNET_EDGE");
            readback = SetDelimitedValue(readback, ReadbackKeys.ExecutionTriggerState, "BLOCKED_BY_ECONOMIC_GATE");
            readback = SetDelimitedValue(readback, ReadbackKeys.OrderSubmitResult, "BLOCKED_NO_EXECUTABLE_EDGE");
            readback = SetDelimitedValue(readback, ReadbackKeys.ReadyState, "BLOCKED_NO_EXECUTABLE_EDGE");
            session.SurvivorProductReadbackBundle = SanitizeHotSessionLegacyPublicText(readback);
        }


        private static void SanitizeHotSessionLegacyFields(ExecutionSessionState session)
        {
            if (session == null)
                return;
            session.FullyLoadedCostStackVerdict = SanitizeHotSessionLegacyPublicText(session.FullyLoadedCostStackVerdict);
            session.ProfitSurgeryBundle = SanitizeHotSessionLegacyPublicText(session.ProfitSurgeryBundle);
            session.RouteProofBundle = SanitizeHotSessionLegacyPublicText(session.RouteProofBundle);
            session.OwnerWeaknessProofBundle = SanitizeHotSessionLegacyPublicText(session.OwnerWeaknessProofBundle);
            session.RescueCourtBundle = SanitizeHotSessionLegacyPublicText(session.RescueCourtBundle);
            session.ReplayLiveEntryParityBundle = SanitizeHotSessionLegacyPublicText(session.ReplayLiveEntryParityBundle);
            session.FirstTradeV5ActiveBoard = SanitizeHotSessionLegacyPublicText(session.FirstTradeV5ActiveBoard);
        }

        private static void SanitizeRuntimeTextFile(string path)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                    return;
                string text = File.ReadAllText(path);
                string sanitized = SanitizeHotSessionLegacyPublicText(text);
                if (!string.Equals(text, sanitized, StringComparison.Ordinal))
                    File.WriteAllText(path, sanitized, System.Text.Encoding.UTF8);
            }
            catch
            {
            }
        }

        private void SaveSessionState(CanonicalPaths paths, ExecutionSessionState session, string writerService, string writerRole)
        {
            session.Classification = DetermineClassification(session);
            var path = Path.Combine(paths.RuntimeLiveRoot, SessionFile);
            long started = Stopwatch.GetTimestamp();
            long before = GetFileSizeSafe(path);
            WriteSessionWriterTrace(paths, "BEFORE_SAVE_SESSION", session, path, before, before, 0L, null, "SAVE_SESSION_BEGIN", writerService);
            WriteSessionWriterTrace(paths, "BEFORE_SaveSessionState", session, path, before, before, 0L, null, "BEGIN_SAVE_SESSION", writerService);
            try
            {
                ApplyExecutionSessionRefreshDiagnostics(session, SafeText(session.ExecutionSessionRefreshVerdict, "EXECUTION_SESSION_REFRESH_OK"), SafeText(session.ExecutionSessionRefreshBlocker, "NONE"), SafeText(session.ExecutionSessionWriterOwner, "FastLoopOrchestrator.RunCycle"), 0, writerService);
                NormalizeHydratedOpenProofBeforeSave(session);
                NormalizeProofReconciliationContract(session);
                ApplyPermanentAutonomyContract(session);
                NormalizeCanonicalProofOwnerBeforeSave(session);
                NormalizeCanonicalExecutionOwnerBeforeSave(session);
                NormalizeMakerRouteCompatibilityBeforeSave(session);
                UpdateMakerRouteProofCollectorBeforeSaveRuntime.UpdateMakerRouteProofCollectorBeforeSave(session);
                EnsureActiveSessionIdentity(session);
                EnsureSpeedDominionSessionBundles(session);
                ApplySystemStatePrimaryBlockerBeforeSave(paths, session);
                NormalizeNoExecutableEconomicReadinessBeforeSave(paths, session);
                RestoreKnownApexPendingExitPositionTruth(session);
                RestoreKnownApexPendingEntryOrderTruthFromSummary(session);
                EnsureActiveSessionIdentity(session);
                ClearStaleFlatAccountActiveProofTruth(session);
                EnsureMoneyPrinterAutonomyTruthBeforeSave(paths, session);
                session.ExecutionTruth = BuildExecutionTruthDtoFromSessionRuntime.BuildExecutionTruthDtoFromSession(session);
                AlignClosedSessionOwnerWithExecutionTruth(session);
                NormalizeTerminalEvaluatedProofOwnerMemory(session);
                AlignFlatSessionOwnerWithCurrentPilot(session);
                AlignManagedActiveProofReadbackBeforeSave(session);
                NormalizeNoExecutableEconomicReadinessBeforeSave(paths, session);
                ApplyCriticalSurfacePrefixRuntime.ApplyCriticalSurfacePrefix(session);
                session.ExecutionTruth = BuildExecutionTruthDtoFromSessionRuntime.BuildExecutionTruthDtoFromSession(session);
                AlignClosedSessionOwnerWithExecutionTruth(session);
                PersistSessionSidecars(paths, session, writerService);
                ApplyHotSessionCompaction(session);
                var toSave = CloneWithoutEvents(session);
                NormalizeProofReconciliationContract(toSave);
                ApplyPermanentAutonomyContract(toSave);
                NormalizeCanonicalProofOwnerBeforeSave(toSave);
                NormalizeCanonicalExecutionOwnerBeforeSave(toSave);
                NormalizeMakerRouteCompatibilityBeforeSave(toSave);
                UpdateMakerRouteProofCollectorBeforeSaveRuntime.UpdateMakerRouteProofCollectorBeforeSave(toSave);
                EnsureActiveSessionIdentity(toSave);
                EnsureSpeedDominionSessionBundles(toSave);
                ApplySystemStatePrimaryBlockerBeforeSave(paths, toSave);
                NormalizeNoExecutableEconomicReadinessBeforeSave(paths, toSave);
                RestoreKnownApexPendingExitPositionTruth(toSave);
                RestoreKnownApexPendingEntryOrderTruthFromSummary(toSave);
                EnsureActiveSessionIdentity(toSave);
                ClearStaleFlatAccountActiveProofTruth(toSave);
                EnsureMoneyPrinterAutonomyTruthBeforeSave(paths, toSave);
                toSave.ExecutionTruth = BuildExecutionTruthDtoFromSessionRuntime.BuildExecutionTruthDtoFromSession(toSave);
                AlignClosedSessionOwnerWithExecutionTruth(toSave);
                NormalizeTerminalEvaluatedProofOwnerMemory(toSave);
                AlignFlatSessionOwnerWithCurrentPilot(toSave);
                AlignManagedActiveProofReadbackBeforeSave(toSave);
                NormalizeNoExecutableEconomicReadinessBeforeSave(paths, toSave);
                ApplyCriticalSurfacePrefixRuntime.ApplyCriticalSurfacePrefix(toSave);
                string executionSessionWriteNow = DateTime.UtcNow.ToString("O");
                toSave.LastUpdatedUtc = executionSessionWriteNow;
                toSave.ExecutionSessionLastWriteUtc = executionSessionWriteNow;
                toSave.ExecutionSessionAgeSec = 0;
                toSave.ExecutionSessionWriterState = "EXECUTION_SESSION_WRITER_ACTIVE";
                toSave.ExecutionSessionWriterOwner = string.IsNullOrWhiteSpace(writerRole) ? "FastLoopOrchestrator.RunCycle" : writerRole;
                toSave.ExecutionSessionWriterService = string.IsNullOrWhiteSpace(writerService) ? "UNKNOWN_SERVICE" : writerService;
                toSave.ExecutionSessionWriterPid = Process.GetCurrentProcess().Id;
                toSave.ExecutionTruth = BuildExecutionTruthDtoFromSessionRuntime.BuildExecutionTruthDtoFromSession(toSave);
                AlignClosedSessionOwnerWithExecutionTruth(toSave);
                CompactExecutionTruthDtoForHotSession(toSave.ExecutionTruth);
                ApplyHotSessionCompaction(toSave);
                StripSessionSidecars(toSave);
                WriteSessionWriterAuthority(paths, writerService, writerRole, path);
                WriteSessionWriterTrace(paths, "BEFORE_WriteJson_execution_session_state", toSave, path, before, before, ElapsedMs(started), null, "BEGIN_WRITE_EXECUTION_SESSION", writerService);
                try
                {
                    this.store.WriteJson(path, toSave);
                }
                catch (Exception writeEx)
                {
                    WriteSessionWriterTrace(paths, "CATCH_WriteJson_Exception", toSave, path, before, GetFileSizeSafe(path), ElapsedMs(started), writeEx, ClassifyWriteException(writeEx), writerService);
                    throw;
                }
                long after = GetFileSizeSafe(path);
                WriteSessionWriterTrace(paths, "AFTER_WriteJson_execution_session_state", toSave, path, before, after, ElapsedMs(started), null, "WRITE_EXECUTION_SESSION_OK", writerService);
                WriteOrderLifecycleLedger(paths, toSave);
                EnforceRuntimeRetentionCaps(paths);
                WriteEq10ExportsBundles(toSave);
                WriteSessionWriterTrace(paths, "AFTER_SaveSessionState", toSave, path, before, after, ElapsedMs(started), null, "SAVE_SESSION_OK", writerService);
                WriteSessionWriterTrace(paths, "AFTER_SAVE_SESSION", toSave, path, before, after, ElapsedMs(started), null, "SAVE_SESSION_OK", writerService);
            }
            catch (Exception ex)
            {
                WriteSessionWriterTrace(paths, "CATCH_SaveSessionState_Exception", session, path, before, GetFileSizeSafe(path), ElapsedMs(started), ex, ClassifyWriteException(ex), writerService);
                throw;
            }
        }


        // ------------------------------------------------------------------------------------------------
        // gathered from ProofExit
        // ------------------------------------------------------------------------------------------------


        // ------------------------------------------------------------------------------------------------
        // gathered from SchedulerRuntime
        // ------------------------------------------------------------------------------------------------

        private static void AddClassificationRecoveryPart(List<string> parts, string name, string value)

        {

            if (parts == null)

                return;

            string safe = SafeText(value, string.Empty);

            if (string.IsNullOrWhiteSpace(safe))

                return;

            if (safe.IndexOf("USDT", StringComparison.OrdinalIgnoreCase) < 0)

                return;

            string safeName = SafeText(name, "surface").Replace("|", "_").Replace("=", "_");

            parts.Add("surface=" + safeName + "|" + safe);

        }

        private static string BuildClassificationRecoverySidecar(ExecutionSessionState session)

        {

            if (session == null)

                return string.Empty;

            var parts = new List<string>();

            AddClassificationRecoveryPart(parts, "decision_card_truth", session.DecisionCardTruth);

            AddClassificationRecoveryPart(parts, "adaptive_horizon_board", session.AdaptiveHorizonBoard);

            AddClassificationRecoveryPart(parts, "ev_ranking_board", session.EvRankingBoard);

            AddClassificationRecoveryPart(parts, "oos_pass_mtc_proximity_board", session.OosPassMtcProximityBoard);

            AddClassificationRecoveryPart(parts, "oos_near_pass_queue", session.OosNearPassQueue);

            AddClassificationRecoveryPart(parts, "oos_near_pass_repair_board", session.OosNearPassRepairBoard);

            AddClassificationRecoveryPart(parts, "oos_pass_dry_gate_board", session.OosPassDryGateBoard);

            AddClassificationRecoveryPart(parts, "cost_compression_watchlist", session.CostCompressionWatchlist);

            AddClassificationRecoveryPart(parts, "near_legal_cost_unlock_board", session.NearLegalCostUnlockBoard);

            AddClassificationRecoveryPart(parts, "event_strength_queue_board", session.EventStrengthQueueBoard);

            AddClassificationRecoveryPart(parts, "market_radar_board", session.MarketRadarBoard);

            AddClassificationRecoveryPart(parts, "no_legal_slot_ranked_rejects", session.NoLegalSlotRankedRejects);

            AddClassificationRecoveryPart(parts, "survivor_product_readback_bundle", session.SurvivorProductReadbackBundle);

            if (parts.Count <= 0)

                return string.Empty;

            parts.Insert(0, "summary=CLASSIFICATION_RECOVERY_SIDECAR|source=EXISTING_HOT_SESSION_SURFACES|rows=" + parts.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));

            return string.Join(" || ", parts.ToArray());

        }

        private static string BuildClassificationSidecar(ExecutionSessionState session)

        {

            if (session == null)

                return string.Empty;

            string primary = SafeText(session.CandidateClassificationBundle, string.Empty);

            if (!string.IsNullOrWhiteSpace(primary))

                return primary;

            return BuildClassificationRecoverySidecar(session);

        }


        private static string BuildFactoryDebugSidecar(ExecutionSessionState session)

        {

            if (session == null)

                return string.Empty;

            return "{"

                + "\"top_successor_candidate_bundle\":\"" + JsonEscape(SafeText(session.TopSuccessorCandidateBundle, string.Empty)) + "\","

                + "\"top_successor_candidate_bundle\":\"" + JsonEscape(SafeText(session.TopSuccessorCandidateBundle, string.Empty)) + "\","

                + "\"first_trade_v5_rejected_board\":\"" + JsonEscape(SafeText(session.FirstTradeV5RejectedBoard, string.Empty)) + "\","

                + "\"first_trade_v5_killed_board\":\"" + JsonEscape(SafeText(session.FirstTradeV5KilledBoard, string.Empty)) + "\""

                + "}";

        }

        private static string BuildLargeDebugSidecar(ExecutionSessionState session)

        {

            if (session == null)

                return string.Empty;

            return "{"

                + "\"final_edge_solver_dominion_bundle\":\"" + JsonEscape(SafeText(session.FinalEdgeSolverDominionBundle, string.Empty)) + "\","

                + "\"survivor_product_readback_bundle\":\"" + JsonEscape(SafeText(session.SurvivorProductReadbackBundle, string.Empty)) + "\","

                + "\"rescue_court_bundle\":\"" + JsonEscape(SafeText(session.RescueCourtBundle, string.Empty)) + "\","

                + "\"rescue_court_bundle\":\"" + JsonEscape(SafeText(session.RescueCourtBundle, string.Empty)) + "\","

                + "\"lag_radar_v2_bundle\":\"" + JsonEscape(SafeText(session.LagRadarV2Bundle, string.Empty)) + "\","

                + "\"worker_layer_bundle\":\"" + JsonEscape(SafeText(session.WorkerLayerBundle, string.Empty)) + "\""

                + "}";

        }

        private static string ClassifyWriteException(Exception ex)

        {

            if (ex == null)

                return "WRITE_OK";

            string text = ex.ToString();

            if (text.IndexOf("UnauthorizedAccess", StringComparison.OrdinalIgnoreCase) >= 0 || text.IndexOf("Access", StringComparison.OrdinalIgnoreCase) >= 0)

                return "STALE_WRITE_FAILED_PERMISSION_DENIED";

            if (text.IndexOf("being used by another process", StringComparison.OrdinalIgnoreCase) >= 0 || text.IndexOf("lock", StringComparison.OrdinalIgnoreCase) >= 0)

                return "STALE_FILE_LOCKED";

            if (text.IndexOf("DirectoryNotFound", StringComparison.OrdinalIgnoreCase) >= 0 || text.IndexOf("Could not find a part of the path", StringComparison.OrdinalIgnoreCase) >= 0)

                return "STALE_PATH_MISMATCH";

            if (ex is IOException)

                return "STALE_WRITE_FAILED";

            return "STALE_EXCEPTION";

        }

        private static long ElapsedMs(long started)

        {

            if (started <= 0L)

                return 0L;

            return (long)((Stopwatch.GetTimestamp() - started) * 1000.0 / Stopwatch.Frequency);

        }


        private void PersistSessionSidecars(CanonicalPaths paths, ExecutionSessionState session, string writerService)

        {

            if (paths == null || session == null)

                return;

            long started = Stopwatch.GetTimestamp();

            string sidecarPath = Path.Combine(paths.RuntimeLiveRoot, SessionClassificationBundleFile);

            WriteSessionWriterTrace(paths, "BEFORE_PersistSessionSidecars", session, sidecarPath, GetFileSizeSafe(sidecarPath), GetFileSizeSafe(sidecarPath), 0L, null, "BEGIN_PERSIST_SIDECARS", writerService);

            try

            {

                WriteSidecarText(paths, session, sidecarPath, BuildClassificationSidecar(session), writerService);

                WriteSidecarText(paths, session, Path.Combine(paths.RuntimeLiveRoot, SessionFactoryDebugBundleFile), BuildFactoryDebugSidecar(session), writerService);

                WriteSidecarText(paths, session, Path.Combine(paths.RuntimeLiveRoot, SessionLargeDebugBundleFile), BuildLargeDebugSidecar(session), writerService);

                TrimTraceFileTail(Path.Combine(paths.RuntimeLiveRoot, "last_closed_persist_trace.log"), WriterTraceMaxBytes);

                WriteSessionWriterTrace(paths, "AFTER_PersistSessionSidecars", session, sidecarPath, 0L, GetFileSizeSafe(sidecarPath), ElapsedMs(started), null, "PERSIST_SIDECARS_OK", writerService);

            }

            catch (Exception ex)

            {

                WriteSessionWriterTrace(paths, "CATCH_PersistSessionSidecars_Exception", session, sidecarPath, 0L, GetFileSizeSafe(sidecarPath), ElapsedMs(started), ex, ClassifyWriteException(ex), writerService);

                throw;

            }

        }

        private static void RotateSidecarIfLarge(string path)

        {

            try

            {

                if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))

                    return;

                var info = new FileInfo(path);

                if (info.Length <= GetSidecarMaxChars(path))

                    return;

                File.Copy(path, path + ".1", true);

            }

            catch

            {

            }

        }

        private void WriteSessionWriterAuthority(CanonicalPaths paths, string writerService, string writerRole, string path)

        {

            if (paths == null)

                return;

            var authority = new

            {

                writer_service = SafeText(writerService, "UNKNOWN_SERVICE"),

                writer_pid = Process.GetCurrentProcess().Id,

                writer_role = SafeText(writerRole, "execution-plane"),

                reader_services = "control-plane",

                lock_owner = SafeText(writerService, "UNKNOWN_SERVICE"),

                path = path ?? string.Empty,

                verdict = "EXECUTION_SESSION_WRITER_AUTHORITY_DECLARED"

            };

            try

            {

                if (!string.IsNullOrEmpty(paths.RuntimeLiveRoot))

                {

                    Directory.CreateDirectory(paths.RuntimeLiveRoot);

                }

            }

            catch { }


            for (int attempt = 0; attempt < 3; attempt++)

            {

                try

                {

                    this.store.WriteJson(Path.Combine(paths.RuntimeLiveRoot, SessionWriterAuthorityFile), authority);

                    break;

                }

                catch (IOException)

                {

                    if (attempt == 2) throw;

                    System.Threading.Thread.Sleep(15);

                }

            }

        }

        private void WriteSidecarText(CanonicalPaths paths, ExecutionSessionState session, string path, string content, string writerService)

        {

            if (string.IsNullOrWhiteSpace(content))

                return;

            long started = Stopwatch.GetTimestamp();

            long before = GetFileSizeSafe(path);

            WriteSessionWriterTrace(paths, "BEFORE_WriteJson_sidecar", session, path, before, before, 0L, null, "BEGIN_WRITE_SIDECAR", writerService);

            try

            {

                if (paths != null && !string.IsNullOrEmpty(paths.RuntimeLiveRoot))

                {

                    Directory.CreateDirectory(paths.RuntimeLiveRoot);

                }

                if (!string.IsNullOrEmpty(path))

                {

                    string dir = Path.GetDirectoryName(path);

                    if (!string.IsNullOrEmpty(dir))

                    {

                        Directory.CreateDirectory(dir);

                    }

                }

                RotateSidecarIfLarge(path);

                for (int attempt = 0; attempt < 3; attempt++)

                {

                    try

                    {

                        this.store.WriteText(path, CapSidecarText(path, content ?? string.Empty));

                        break;

                    }

                    catch (IOException)

                    {

                        if (attempt == 2) throw;

                        System.Threading.Thread.Sleep(15);

                    }

                }

            }

            catch (Exception ex)

            {

                WriteSessionWriterTrace(paths, "CATCH_WriteJson_Exception", session, path, before, GetFileSizeSafe(path), ElapsedMs(started), ex, ClassifyWriteException(ex), writerService);

                throw;

            }

            WriteSessionWriterTrace(paths, "AFTER_WriteJson_sidecar", session, path, before, GetFileSizeSafe(path), ElapsedMs(started), null, "WRITE_SIDECAR_OK", writerService);

        }
    }
}
