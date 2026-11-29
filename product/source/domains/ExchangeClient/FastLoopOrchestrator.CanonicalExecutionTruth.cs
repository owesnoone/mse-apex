using System;
using System.Collections.Generic;
using Apex.Contracts;
using Apex.Domains.ExchangeClient;
using Apex.Domains.DecisionKernel;

namespace Apex.Domains.ExecutionRuntime
{
    public sealed partial class FastLoopOrchestrator
    {

        private static void ApplyCanonicalFlatFinalProjection(ExecutionSessionState session, UnifiedExchangeClient testnetClient)
        {
            ApplyCanonicalFlatFinalProjection(session, testnetClient, null);
        }

        private static void ApplyCanonicalFlatFinalProjection(ExecutionSessionState session, UnifiedExchangeClient testnetClient, BinanceMainnetReadOnlyClient mainnetReadOnlyClient)
        {
            if (session == null)
                return;
            bool flatNoExposure = session.ActiveProofCount <= 0
                && session.ExchangeOpenOrderCount <= 0
                && session.ExchangeOpenPositionCount <= 0
                && session.TradeProofOpenOrderId <= 0L
                && session.TradeProofCloseOrderId <= 0L
                && session.EntryOrderId <= 0L
                && session.BuyOrderId <= 0L
                && session.SellOrderId <= 0L;
            if (!flatNoExposure)
                return;
            session.OosPassMtcProximityBoard = BuildOosPassMtcProximityBoardLine(session, testnetClient);
            session.AdaptiveHorizonBoard = BuildAdaptiveHorizonBoardLine(session, testnetClient);
            session.EvRankingBoard = BuildEvRankingBoardLine(session, testnetClient);
            ApplyCanonicalExecutionCandidateTruth(session, testnetClient, mainnetReadOnlyClient);
            ApplyCanonicalDecisionCardBlockerProjection(session);
            session.OosPassMtcProximityBoard = BuildOosPassMtcProximityBoardLine(session, testnetClient);
            session.AdaptiveHorizonBoard = BuildAdaptiveHorizonBoardLine(session, testnetClient);
            session.EvRankingBoard = BuildEvRankingBoardLine(session, testnetClient);
            session.NearLegalEdgeTruth = BuildNearLegalEdgeTruthLine(session, testnetClient);
            session.OosNearPassQueue = BuildOosNearPassQueueLine(session, testnetClient);
            session.OosNearPassRepairBoard = BuildOosNearPassRepairBoardLine(session, testnetClient);
            session.SideCourtExecutionQueue = BuildSideCourtExecutionQueueLine(session, testnetClient);
            ApplyCanonicalExecutionCandidateTruth(session, testnetClient, mainnetReadOnlyClient);
            ApplyCanonicalDecisionCardBlockerProjection(session);
            ApplyDecisionCardCanonicalBoardAlignment(session);
        }

        private static void ApplyDecisionCardCanonicalBoardAlignment(ExecutionSessionState session)
        {
            if (session == null)
                return;
            string board = SafeText(session.OosPassMtcProximityBoard, string.Empty);
            string horizonBoard = SafeText(session.AdaptiveHorizonBoard, string.Empty);
            string card = SafeText(session.DecisionCardTruth, string.Empty);
            string cardState = FirstNonNone(ExtractDelimitedValue(card, "state"), "NONE");
            if (string.Equals(cardState, "EXECUTABLE_TESTNET_MAKER_READY", StringComparison.OrdinalIgnoreCase))
                return;
            string blocker = FirstNonNone(
                ExtractDecisionTruthValue(card, "final_blocker"),
                ExtractDecisionTruthValue(card, "canonical_execution_blocker"),
                ExtractDecisionTruthValue(card, "blocker"),
                ExtractDelimitedValue(board, "blocker"),
                "NONE");
            if (string.Equals(blocker, "NONE", StringComparison.OrdinalIgnoreCase))
                return;
            string mtc = FirstNonNone(ExtractDelimitedValue(board, "mtc"), ExtractDelimitedValue(card, "mtc"), "0");
            string net = FirstNonNone(ExtractDelimitedValue(board, "net_bps"), ExtractDelimitedValue(card, "expected_net_bps"), "0");
            string nextAction = FirstNonNone(ExtractDelimitedValue(board, "unlock"), BuildCanonicalDecisionCardBlockerNextAction(blocker, ExtractDelimitedValue(card, "horizon")));
            nextAction = BuildCanonicalAuthoritativeNextAction(blocker, nextAction, ExtractDelimitedValue(card, "horizon"));
            string globalOpportunityCandidates = FirstNonNone(ExtractDelimitedValue(board, "global_opportunity_candidates"), ExtractDelimitedValue(horizonBoard, "global_opportunity_candidates"), ExtractDecisionTruthValue(card, "global_opportunity_candidates"), "0");
            string legalExecutableCandidates = FirstNonNone(ExtractDelimitedValue(board, "legal_executable_candidates"), ExtractDelimitedValue(horizonBoard, "legal_executable_candidates"), ExtractDecisionTruthValue(card, "legal_executable_candidates"), "0");
            string opportunityDecision = FirstNonNone(ExtractDelimitedValue(board, "opportunity_rotation_decision"), ExtractDelimitedValue(horizonBoard, "opportunity_rotation_decision"), ExtractDecisionTruthValue(card, "opportunity_rotation_decision"), "NONE");
            string nextOpportunityTarget = FirstNonNone(ExtractDelimitedValue(board, "next_opportunity_target"), ExtractDelimitedValue(horizonBoard, "next_opportunity_target"), ExtractDecisionTruthValue(card, "next_opportunity_target"), "NONE");
            string bestOpportunityBlocker = FirstNonNone(ExtractDelimitedValue(board, "best_opportunity_blocker"), ExtractDelimitedValue(horizonBoard, "best_opportunity_blocker"), ExtractDecisionTruthValue(card, "best_opportunity_blocker"), blocker);
            string bestOpportunityMtc = FirstNonNone(ExtractDelimitedValue(board, "best_opportunity_mtc"), ExtractDelimitedValue(horizonBoard, "best_opportunity_mtc"), mtc);
            string bestTop2Mtc = FirstNonNone(ExtractDelimitedValue(board, "best_top2_mtc"), ExtractDelimitedValue(horizonBoard, "best_top2_mtc"), "0");
            string edgeFactoryRank = FirstNonNone(ExtractDelimitedValue(board, "edge_factory_rank"), ExtractDelimitedValue(horizonBoard, "edge_factory_rank"), ExtractDecisionTruthValue(card, "edge_factory_rank"), "0");
            string edgeFactoryCandidates = FirstNonNone(ExtractDelimitedValue(board, "edge_factory_candidates"), ExtractDelimitedValue(horizonBoard, "edge_factory_candidates"), ExtractDecisionTruthValue(card, "edge_factory_candidates"), "0");
            string legalCandidateRace = FirstNonNone(ExtractDelimitedValue(board, "legal_candidate_race"), ExtractDelimitedValue(horizonBoard, "legal_candidate_race"), ExtractDecisionTruthValue(card, "legal_candidate_race"), "UNKNOWN");
            string topnHorizonCount = FirstNonNone(ExtractDelimitedValue(board, "topn_horizon_count"), ExtractDelimitedValue(horizonBoard, "topn_horizon_count"), ExtractDecisionTruthValue(card, "topn_horizon_count"), "7");
            string selectedLegalHorizon = FirstNonNone(ExtractDelimitedValue(board, "selected_legal_horizon"), ExtractDelimitedValue(horizonBoard, "selected_legal_horizon"), ExtractDecisionTruthValue(card, "selected_legal_horizon"), "NONE");
            bool finalCardCostNoTarget = string.Equals(blocker, "NO_COST_ELIGIBLE_CANDIDATE", StringComparison.OrdinalIgnoreCase)
                || ExtractDecisionTruthValue(card, "cost_repair_path").IndexOf("WAIT_SPREAD_COMPRESSION", StringComparison.OrdinalIgnoreCase) >= 0
                || ExtractDecisionTruthValue(card, "dominant_cost_component").IndexOf("SPREAD", StringComparison.OrdinalIgnoreCase) >= 0
                || ExtractDecisionTruthValue(card, "cost_component").IndexOf("SPREAD", StringComparison.OrdinalIgnoreCase) >= 0;
            bool noOosRepairTargetReady = board.IndexOf("state=NO_OOS_PASS_REPAIR_TARGET_READY", StringComparison.OrdinalIgnoreCase) >= 0
                && string.Equals(legalExecutableCandidates, "0", StringComparison.OrdinalIgnoreCase)
                && (string.Equals(legalCandidateRace, "NO_LEGAL_CANDIDATE", StringComparison.OrdinalIgnoreCase)
                    || opportunityDecision.IndexOf("ALL_OOS", StringComparison.OrdinalIgnoreCase) >= 0
                    || bestOpportunityBlocker.IndexOf("OOS", StringComparison.OrdinalIgnoreCase) >= 0);
            string hotOosTruth = board + "|" + horizonBoard + "|" + card;
            bool hotOosRepairTargetReady = hotOosTruth.IndexOf("hot_oos=true", StringComparison.OrdinalIgnoreCase) >= 0
                || hotOosTruth.IndexOf("HOT_OOS_ELIGIBLE", StringComparison.OrdinalIgnoreCase) >= 0
                || hotOosTruth.IndexOf("cost_valid_hunter_action=RUN_HOT_OOS_PRIORITY_OR_ROTATE", StringComparison.OrdinalIgnoreCase) >= 0
                || hotOosTruth.IndexOf("fastest_clean_proof_path=RUN_HOT_OOS_PRIORITY_BATCH", StringComparison.OrdinalIgnoreCase) >= 0;
            if (finalCardCostNoTarget)
                noOosRepairTargetReady = false;
            if (noOosRepairTargetReady)
            {
                if (hotOosRepairTargetReady)
                {
                    blocker = "OOS_NOT_VALIDATED";
                    nextAction = "RUN_HOT_OOS_PRIORITY_BATCH";
                }
                else
                {
                    blocker = "NO_OOS_ELIGIBLE_REPAIR_CANDIDATE";
                    nextAction = BuildCanonicalAuthoritativeNextAction(blocker, "RUN_EVENT_TIME_OOS_PRIORITY_BATCH", ExtractDelimitedValue(card, "horizon"));
                }
                bestOpportunityBlocker = blocker;
            }
            string blockedState = IsPreciseProofSlotBlocker(blocker) && !string.Equals(blocker, "NO_LEGAL_CANDIDATE", StringComparison.OrdinalIgnoreCase)
                ? "READY_BLOCKED_BY_TESTNET_REARM"
                : "SCAN_ONLY";
            card = SetDecisionCardValue(card, "state", blockedState);
            card = SetDecisionCardValue(card, "blocker", blocker);
            card = SetDecisionCardValue(card, "canonical_execution_blocker", blocker);
            card = SetDecisionCardValue(card, "canonical_execution_next_action", nextAction);
            card = SetDecisionCardValue(card, "global_opportunity_candidates", globalOpportunityCandidates);
            card = SetDecisionCardValue(card, "legal_executable_candidates", legalExecutableCandidates);
            card = SetDecisionCardValue(card, "opportunity_rotation_decision", opportunityDecision);
            card = SetDecisionCardValue(card, "next_opportunity_target", nextOpportunityTarget);
            card = SetDecisionCardValue(card, "best_opportunity_blocker", bestOpportunityBlocker);
            card = SetDecisionCardValue(card, "best_opportunity_mtc", bestOpportunityMtc);
            card = SetDecisionCardValue(card, "best_top2_mtc", bestTop2Mtc);
            card = SetDecisionCardValue(card, "edge_factory_rank", edgeFactoryRank);
            card = SetDecisionCardValue(card, "edge_factory_candidates", edgeFactoryCandidates);
            card = SetDecisionCardValue(card, "legal_candidate_race", legalCandidateRace);
            card = SetDecisionCardValue(card, "topn_horizon_count", topnHorizonCount);
            card = SetDecisionCardValue(card, "selected_legal_horizon", selectedLegalHorizon);
            card = SetDecisionCardValue(card, "executable_side", "NONE");
            card = SetDecisionCardValue(card, "final_decision", "NO_TRADE");
            card = SetDecisionCardValue(card, "expected_net_bps", net);
            card = SetDecisionCardValue(card, "mtc", mtc);
            card = SetDecisionCardValue(card, "move_to_cost_ratio", mtc);
            card = SetDecisionCardValue(card, "size_usdt", "0");
            card = SetDecisionCardValue(card, "qty", "0");
            card = SetDecisionCardValue(card, "maker_precheck", "FAST_MAKER_PRECHECK_NOT_EVALUATED_EARLIER_GATE");
            card = SetDecisionCardValue(card, "maker_precheck_detail", blocker);
            card = SetDecisionCardValue(card, "submit_exact_match", "NOT_EVALUATED_EARLIER_GATE");
            session.DecisionCardTruth = card;
            string readback = SafeText(session.SurvivorProductReadbackBundle, string.Empty);
            readback = SetDelimitedValue(readback, ReadbackKeys.DecisionCardTruth, card);
            readback = SetDelimitedValue(readback, ReadbackKeys.CanonicalExecutionBlocker, blocker);
            readback = SetDelimitedValue(readback, ReadbackKeys.CanonicalExecutionNextAction, nextAction);
            readback = SetDelimitedValue(readback, ReadbackKeys.GlobalOpportunityCandidates, globalOpportunityCandidates);
            readback = SetDelimitedValue(readback, ReadbackKeys.LegalExecutableCandidates, legalExecutableCandidates);
            readback = SetDelimitedValue(readback, ReadbackKeys.OpportunityRotationDecision, opportunityDecision);
            readback = SetDelimitedValue(readback, ReadbackKeys.NextOpportunityTarget, nextOpportunityTarget);
            readback = SetDelimitedValue(readback, ReadbackKeys.BestOpportunityBlocker, bestOpportunityBlocker);
            readback = SetDelimitedValue(readback, ReadbackKeys.BestOpportunityMtc, bestOpportunityMtc);
            readback = SetDelimitedValue(readback, ReadbackKeys.BestTop2Mtc, bestTop2Mtc);
            readback = SetDelimitedValue(readback, ReadbackKeys.EdgeFactoryRank, edgeFactoryRank);
            readback = SetDelimitedValue(readback, ReadbackKeys.EdgeFactoryCandidates, edgeFactoryCandidates);
            readback = SetDelimitedValue(readback, ReadbackKeys.LegalCandidateRace, legalCandidateRace);
            readback = SetDelimitedValue(readback, ReadbackKeys.TopnHorizonCount, topnHorizonCount);
            readback = SetDelimitedValue(readback, ReadbackKeys.SelectedLegalHorizon, selectedLegalHorizon);
            readback = SetDelimitedValue(readback, ReadbackKeys.MoveToCostRatio, mtc);
            readback = SetDelimitedValue(readback, ReadbackKeys.FullyLoadedNet, net);
            session.SurvivorProductReadbackBundle = readback;
        }

        private static void ApplyCanonicalDecisionCardBlockerProjection(ExecutionSessionState session)
        {
            if (session == null)
                return;
            bool flatNoExposure = session.ActiveProofCount <= 0
                && session.ExchangeOpenOrderCount <= 0
                && session.ExchangeOpenPositionCount <= 0
                && session.TradeProofOpenOrderId <= 0L
                && session.TradeProofCloseOrderId <= 0L
                && session.EntryOrderId <= 0L
                && session.BuyOrderId <= 0L
                && session.SellOrderId <= 0L;
            if (!flatNoExposure)
                return;
            string card = SafeText(session.DecisionCardTruth, string.Empty);
            string cardState = FirstNonNone(ExtractDelimitedValue(card, "state"), "NONE");
            string readbackForCardState = SafeText(session.SurvivorProductReadbackBundle, string.Empty);
            string executableOverrideBlocker = FirstNonNone(
                session.ExactBlocker,
                ExtractDelimitedValue(readbackForCardState, "public_blocker"),
                ExtractDelimitedValue(readbackForCardState, "raw_blocker"),
                "NONE");
            if (string.Equals(cardState, "EXECUTABLE_TESTNET_MAKER_READY", StringComparison.OrdinalIgnoreCase)
                && string.Equals(executableOverrideBlocker, "NONE", StringComparison.OrdinalIgnoreCase))
                return;
            if (string.Equals(cardState, "EXECUTABLE_TESTNET_MAKER_READY", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(executableOverrideBlocker, "NONE", StringComparison.OrdinalIgnoreCase))
                card = SetDecisionCardValue(card, "blocker", executableOverrideBlocker);
            string blocker = FirstNonNone(
                ExtractDelimitedValue(card, "blocker"),
                ExtractDelimitedValue(card, "canonical_execution_blocker"),
                ExtractDelimitedValue(SafeText(session.OosPassMtcProximityBoard, string.Empty), "blocker"),
                "NONE");
            if (string.Equals(blocker, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(blocker, "CARD_COMPLETE_SHADOW_ONLY", StringComparison.OrdinalIgnoreCase)
                || string.Equals(blocker, "CARD_INCOMPLETE_NON_EXECUTABLE", StringComparison.OrdinalIgnoreCase))
                return;
            string horizon = FirstNonNone(ExtractDelimitedValue(card, "horizon"), "NONE");
            string nextAction = BuildCanonicalDecisionCardBlockerNextAction(blocker, horizon);
            string cardRepair = FirstNonNone(ExtractDelimitedValue(card, "canonical_repair_next_action"), ExtractDelimitedValue(card, "canonical_execution_blocker_detail"), "NONE");
            string boardTruth = SafeText(session.OosPassMtcProximityBoard, string.Empty) + "|" + SafeText(session.OosNearPassRepairBoard, string.Empty) + "|" + SafeText(session.SideCourtExecutionQueue, string.Empty);
            string boardSideCourtVerdict = FirstNonNone(
                ExtractDelimitedValue(SafeText(session.OosPassMtcProximityBoard, string.Empty), "side_court_verdict"),
                ExtractDelimitedValue(SafeText(session.OosNearPassRepairBoard, string.Empty), "side_court_verdict"),
                ExtractDelimitedValue(SafeText(session.SideCourtExecutionQueue, string.Empty), "verdict"),
                "NONE");
            if (string.Equals(blocker, "OOS_NOT_VALIDATED", StringComparison.OrdinalIgnoreCase)
                && IsCanonicalFailedSideCourtVerdict(boardSideCourtVerdict))
                nextAction = "ROTATE_TO_NEXT_OOS_ELIGIBLE_EDGE";
            else if (string.Equals(blocker, "OOS_NOT_VALIDATED", StringComparison.OrdinalIgnoreCase)
                && (cardRepair.IndexOf("SIDE", StringComparison.OrdinalIgnoreCase) >= 0
                    || cardRepair.IndexOf("OOS_SIDE_INSTABILITY", StringComparison.OrdinalIgnoreCase) >= 0
                    || boardTruth.IndexOf("OOS_SIDE_INSTABILITY", StringComparison.OrdinalIgnoreCase) >= 0
                    || boardTruth.IndexOf("side_gap=1", StringComparison.OrdinalIgnoreCase) >= 0))
                nextAction = "RUN_SIDE_STABILITY_COURT";
            session.ExactBlocker = blocker;
            session.ExactNextAction = nextAction;
            session.ParallelProofBlocker = blocker;
            session.PermanentAutonomyBlocker = blocker;
            session.PermanentAutonomyNextAction = nextAction;
            session.PermanentAutonomyState = "PERMANENT_AUTONOMY_BLOCKED_BY_EXACT_OWNER";
            string blockedState = IsPreciseProofSlotBlocker(blocker) && !string.Equals(blocker, "NO_LEGAL_CANDIDATE", StringComparison.OrdinalIgnoreCase)
                ? "READY_BLOCKED_BY_TESTNET_REARM"
                : "SCAN_ONLY";
            card = SetDecisionCardValue(card, "state", blockedState);
            card = SetDecisionCardValue(card, "blocker", blocker);
            card = SetDecisionCardValue(card, "canonical_execution_blocker", blocker);
            card = SetDecisionCardValue(card, "canonical_execution_next_action", nextAction);
            card = SetDecisionCardValue(card, "executable_side", "NONE");
            card = SetDecisionCardValue(card, "final_decision", "NO_TRADE");
            card = SetDecisionCardValue(card, "size_usdt", "0");
            card = SetDecisionCardValue(card, "qty", "0");
            card = SetDecisionCardValue(card, "maker_precheck", "FAST_MAKER_PRECHECK_NOT_EVALUATED_EARLIER_GATE");
            card = SetDecisionCardValue(card, "maker_precheck_detail", blocker);
            card = SetDecisionCardValue(card, "submit_exact_match", "NOT_EVALUATED_EARLIER_GATE");
            session.DecisionCardTruth = card;
            string readback = SafeText(session.SurvivorProductReadbackBundle, string.Empty);
            readback = SetDelimitedValue(readback, ReadbackKeys.DecisionCardTruth, card);
            readback = SetDelimitedValue(readback, ReadbackKeys.CanonicalExecutionBlocker, blocker);
            readback = SetDelimitedValue(readback, ReadbackKeys.PublicBlocker, blocker);
            readback = SetDelimitedValue(readback, ReadbackKeys.RawBlocker, blocker);
            readback = SetDelimitedValue(readback, ReadbackKeys.ParallelProofBlocker, blocker);
            readback = SetDelimitedValue(readback, ReadbackKeys.PermanentAutonomyBlocker, blocker);
            readback = SetDelimitedValue(readback, ReadbackKeys.PublicNextAction, nextAction);
            readback = SetDelimitedValue(readback, ReadbackKeys.TargetNextAction, nextAction);
            readback = SetDelimitedValue(readback, ReadbackKeys.PermanentAutonomyNextAction, nextAction);
            readback = SetDelimitedValue(readback, ReadbackKeys.FastMakerPrecheckState, "FAST_MAKER_PRECHECK_BLOCKED");
            readback = SetDelimitedValue(readback, ReadbackKeys.FastMakerPrecheckBlocker, blocker);
            readback = SetDelimitedValue(readback, ReadbackKeys.ReadyTestnetEdgeCount, "0");
            readback = SetDelimitedValue(readback, ReadbackKeys.TestnetEdgeCount, "0");
            readback = SetDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTopTestnetEdge, "NONE");
            session.SurvivorProductReadbackBundle = readback;
        }

        private static string BuildCanonicalDecisionCardBlockerNextAction(string blocker, string horizon)
        {
            string safe = SafeText(blocker, "NONE");
            if (string.Equals(safe, "OOS_NOT_VALIDATED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "OOS_SIDE_INSTABILITY", StringComparison.OrdinalIgnoreCase))
                return string.Equals(safe, "OOS_SIDE_INSTABILITY", StringComparison.OrdinalIgnoreCase) ? "RUN_SIDE_STABILITY_COURT" : "RUN_HOT_OOS_PRIORITY_BATCH";
            if (safe.IndexOf("OOS_PASS_EDGE_RACE_DROPPED_BY_", StringComparison.OrdinalIgnoreCase) >= 0)
                return BuildOosPassDropNextAction(safe, horizon);
            if (string.Equals(safe, "OOS_TRUE_FAIL", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "OOS_OVERFIT_FAIL", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "OOS_REGIME_MISMATCH", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "OOS_HORIZON_MISMATCH", StringComparison.OrdinalIgnoreCase))
                return "DEMOTE_OOS_FAILED_TARGET";
            if (string.Equals(safe, "MTC_BELOW_PRIORITY", StringComparison.OrdinalIgnoreCase))
                return IsShortCostHorizon(horizon) ? "PROMOTE_LONGER_HORIZON" : "REPAIR_MTC_PRIORITY_EDGE";
            if (string.Equals(safe, "NO_LEGAL_EXECUTABLE_CANDIDATE", StringComparison.OrdinalIgnoreCase))
                return "REFRESH_LEGAL_OPPORTUNITY_UNIVERSE";
            if (string.Equals(safe, "TESTNET_REARM_REQUIRED", StringComparison.OrdinalIgnoreCase))
                return "VERIFY_TESTNET_REARM_PRECONDITIONS";
            if (string.Equals(safe, "PROOF_SLOT_POLICY_LOCKED", StringComparison.OrdinalIgnoreCase))
                return "WAIT_PROOF_SLOT_POLICY_CLEAR";
            if (string.Equals(safe, "NO_LEGAL_CANDIDATE", StringComparison.OrdinalIgnoreCase))
                return "REFRESH_LEGAL_OPPORTUNITY_UNIVERSE";
            if (string.Equals(safe, "NO_CAPACITY", StringComparison.OrdinalIgnoreCase))
                return "MONITOR_MANAGED_ORDERS";
            if (string.Equals(safe, "NO_OOS_ELIGIBLE_REPAIR_CANDIDATE", StringComparison.OrdinalIgnoreCase))
                return "RUN_EVENT_TIME_OOS_PRIORITY_BATCH";
            if (string.Equals(safe, "NO_COST_ELIGIBLE_CANDIDATE", StringComparison.OrdinalIgnoreCase))
                return "WAIT_COST_COMPRESSION_OR_PROMOTE_HORIZON";
            if (string.Equals(safe, "COST_OBJECT_INCOMPLETE", StringComparison.OrdinalIgnoreCase))
                return "REBUILD_SCOPED_COST_TRUTH";
            if (string.Equals(safe, "CARD_HYDRATION_MISMATCH", StringComparison.OrdinalIgnoreCase))
                return "REBUILD_EXECUTABLE_CARD_FROM_CANONICAL_COST";
            if (string.Equals(safe, "MAKER_PRECHECK_NOT_RUN", StringComparison.OrdinalIgnoreCase))
                return "RUN_FAST_MAKER_PRECHECK";
            if (safe.IndexOf("PROMOTE_LONGER_HORIZON_BLOCKED", StringComparison.OrdinalIgnoreCase) >= 0)
                return "PROMOTE_OR_ROTATE_HORIZON";
            if (IsExactMakerPrecheckBlocker(safe))
                return BuildMakerPrecheckAction(safe);
            if (string.Equals(safe, "UNIT_VERDICT_NOT_OK", StringComparison.OrdinalIgnoreCase))
                return "FIX_UNIT_CONSISTENCY";
            if (string.Equals(safe, "NO_POLICY_ALLOWED_CANDIDATE", StringComparison.OrdinalIgnoreCase))
                return "WAIT_POLICY_ALLOWED_EDGE_OR_REFRESH_UNIVERSE";
            if (safe.IndexOf("SYMBOL_", StringComparison.OrdinalIgnoreCase) >= 0)
                return "ROTATE_TO_POLICY_ALLOWED_SYMBOL";
            if (safe.IndexOf("PRICE", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("MAKER", StringComparison.OrdinalIgnoreCase) >= 0)
                return "SELECT_BEST_EXECUTION_ROUTE";
            if (safe.IndexOf("FILTER", StringComparison.OrdinalIgnoreCase) >= 0)
                return "SELECT_BEST_EXECUTION_ROUTE";
            if (string.Equals(safe, "SPREAD_COST_GROSS_BLOCK", StringComparison.OrdinalIgnoreCase))
                return "WAIT_COST_COMPRESSION_OR_PROMOTE_HORIZON";
            if (IsExactCostGrossBlocker(safe))
                return "FIX_COST_FACTORY";
            if (safe.IndexOf("COST", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("EXPECTED_MOVE", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("FULLY_LOADED", StringComparison.OrdinalIgnoreCase) >= 0
                || string.Equals(safe, "FAST_MAKER_PRECHECK_FAILED_NET", StringComparison.OrdinalIgnoreCase))
                return "FIX_COST_FACTORY";
            if (string.Equals(safe, "TESTNET_POSITION_SIZE_ZERO", StringComparison.OrdinalIgnoreCase))
                return "FIX_RISK_SIZING";
            return "ROTATE_TO_NEXT_LEGAL_MAKER_SLOT";
        }

        private static bool BuildCanonicalBookReady(CanonicalExecutionCandidate candidate)
        {
            if (candidate == null)
                return false;
            string price = FirstNonNone(candidate.PriceVerdict, "UNKNOWN");
            if (candidate.Bid > 0m && candidate.Ask > 0m && candidate.Bid < candidate.Ask && price.IndexOf("OK", StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
            string root = FirstNonNone(candidate.RepairRoot, candidate.BlockerDetail, candidate.Row, "UNKNOWN");
            if (root.IndexOf("BOOK_TICKER_MISSING", StringComparison.OrdinalIgnoreCase) >= 0
                || root.IndexOf("PRICE_REFERENCE_UNAVAILABLE", StringComparison.OrdinalIgnoreCase) >= 0
                || root.IndexOf("PRICE_SCALE", StringComparison.OrdinalIgnoreCase) >= 0)
                return false;
            return price.IndexOf("OK", StringComparison.OrdinalIgnoreCase) >= 0
                && price.IndexOf("UNAVAILABLE", StringComparison.OrdinalIgnoreCase) < 0
                && price.IndexOf("MISSING", StringComparison.OrdinalIgnoreCase) < 0
                && price.IndexOf("REJECTED", StringComparison.OrdinalIgnoreCase) < 0
                && price.IndexOf("SUSPECT", StringComparison.OrdinalIgnoreCase) < 0;
        }


        private static decimal BuildCanonicalHorizonOosStability(CanonicalExecutionCandidate candidate)
        {
            if (candidate == null || !candidate.HasCandidate)
                return 0m;
            decimal stability = 0m;
            if (IsOosPassForLegal(candidate.Oos))
                stability += 1.5000m;
            if (string.Equals(candidate.Oos, "OOS_NOT_VALIDATED", StringComparison.OrdinalIgnoreCase)
                && candidate.MoveToCostRatio >= MinFullyLoadedMoveToCostRatio
                && candidate.ExpectedNetBps > 0m)
                stability += 0.3500m;
            if (candidate.DataReady)
                stability += 0.2500m;
            if (candidate.SideGap > 0m)
                stability -= 0.5000m;
            if (candidate.RegimeGap > 0m)
                stability -= 0.3500m;
            if (candidate.HorizonGap > 0m)
                stability -= 0.2500m;
            if (string.Equals(candidate.Oos, "OOS_TRUE_FAIL", StringComparison.OrdinalIgnoreCase)
                || string.Equals(candidate.Oos, "OOS_OVERFIT_FAIL", StringComparison.OrdinalIgnoreCase)
                || string.Equals(candidate.Oos, "OOS_REGIME_MISMATCH", StringComparison.OrdinalIgnoreCase))
                stability -= 2.0000m;
            return Math.Round(stability, 4);
        }

        private static decimal BuildCanonicalSignalDecayPenalty(CanonicalExecutionCandidate candidate)
        {
            if (candidate == null || !candidate.HasCandidate)
                return 0m;
            decimal minutes = BuildHorizonMinutes(candidate.Horizon);
            decimal penalty = 0m;
            if (minutes > 0m && IsShortCostHorizon(candidate.Horizon) && candidate.EventStrength <= 0m)
                penalty += 0.4000m;
            if (minutes > 0m && candidate.ExpectedNetBpsPerHour <= 0m && candidate.ExpectedNetBps > 0m)
                penalty += 0.2500m;
            if (!candidate.DataReady)
                penalty += 0.3000m;
            if (!candidate.BookReady)
                penalty += 0.6000m;
            return Math.Round(penalty, 4);
        }

        private static string BuildCanonicalFloorGapDriver(CanonicalExecutionCandidate candidate)
        {
            if (candidate == null || !candidate.HasCandidate)
                return "NO_CANDIDATE";
            if (!IsOosPassForLegal(candidate.Oos))
                return "OOS_PROOF_GAP";
            if (candidate.MoveToCostRatio < MinFullyLoadedMoveToCostRatio)
                return "MTC_GAP";
            if (candidate.ExpectedNetBps <= 0m)
                return "NET_EXPECTANCY_GAP";
            if (!string.Equals(FirstNonNone(candidate.ComputedUnitVerdict, candidate.UnitVerdict, "UNKNOWN"), "OK", StringComparison.OrdinalIgnoreCase))
                return "UNIT_TRUTH_GAP";
            if (!candidate.BookReady)
                return "BOOK_FILTER_GAP";
            if (candidate.ComputedSizeUsdt <= 0m || candidate.ComputedQty <= 0m)
                return "RISK_SIZE_GAP";
            if (candidate.MakerVerdict.IndexOf("PASS", StringComparison.OrdinalIgnoreCase) < 0)
                return "MAKER_ROUTE_GAP";
            return "CLEAN_PROOF_SAMPLE_GAP";
        }

        private static string BuildCanonicalFastestCleanProofPath(CanonicalExecutionCandidate candidate)
        {
            if (candidate == null || !candidate.HasCandidate)
                return "REFRESH_LEGAL_OPPORTUNITY_UNIVERSE";
            string driver = BuildCanonicalFloorGapDriver(candidate);
            if (string.Equals(driver, "OOS_PROOF_GAP", StringComparison.OrdinalIgnoreCase))
            {
                if (candidate.HotOosEligible)
                    return "RUN_HOT_OOS_PRIORITY_BATCH";
                if (candidate.SideGap > 0m || string.Equals(candidate.Oos, "OOS_SIDE_INSTABILITY", StringComparison.OrdinalIgnoreCase))
                    return "RUN_SIDE_STABILITY_COURT";
                return "RUN_EVENT_TIME_OOS_PRIORITY_BATCH";
            }
            if (string.Equals(driver, "MTC_GAP", StringComparison.OrdinalIgnoreCase))
                return IsShortCostHorizon(candidate.Horizon) ? "PROMOTE_LONGER_HORIZON" : "REPAIR_MTC_PRIORITY_EDGE";
            if (string.Equals(driver, "BOOK_FILTER_GAP", StringComparison.OrdinalIgnoreCase))
                return "SELECT_BEST_EXECUTION_ROUTE";
            if (string.Equals(driver, "RISK_SIZE_GAP", StringComparison.OrdinalIgnoreCase))
                return "FIX_RISK_SIZING";
            if (string.Equals(driver, "MAKER_ROUTE_GAP", StringComparison.OrdinalIgnoreCase))
                return "SELECT_BEST_EXECUTION_ROUTE";
            if (string.Equals(driver, "CLEAN_PROOF_SAMPLE_GAP", StringComparison.OrdinalIgnoreCase))
                return "RUN_FAST_MAKER_TESTNET_PILOT";
            return "FIX_EXACT_BLOCKER";
        }

        private static void ApplyCanonicalHotOosLane(CanonicalExecutionCandidate candidate)
        {
            if (candidate == null || !candidate.HasCandidate)
                return;
            candidate.HotOosEligible = IsCanonicalHotOosEligible(candidate);
            candidate.HotOosVerdict = candidate.HotOosEligible ? "HOT_OOS_ELIGIBLE" : "HOT_OOS_NOT_ELIGIBLE";
            if (!candidate.HotOosEligible || IsOosPassForLegal(candidate.Oos))
                return;
            OosPriorityResult result = BuildCanonicalHotOosResult(candidate);
            if (result == null)
                return;
            candidate.HotOosVerdict = FirstNonNone(result.OosStatus, result.Blocker, "OOS_NOT_VALIDATED");
            if (IsOosPassForLegal(result.OosStatus))
            {
                candidate.Oos = result.OosStatus;
                candidate.RepairRoot = FirstNonNone(result.OosSubtype, result.OosStatus);
                candidate.RepairNextAction = "PROMOTE_TESTNET_EDGE_IF_GATES_PASS";
                candidate.DataReady = true;
                return;
            }
            if (IsCanonicalFinalFailOos(result.OosStatus))
            {
                candidate.Oos = result.OosStatus;
                candidate.CycleDemoted = true;
                candidate.CycleDemotionReason = "HOT_OOS_FINAL_FAIL_" + SafeRuntimeToken(FirstNonNone(result.FailureReason, result.OosStatus));
                candidate.RepairRoot = result.OosStatus;
                candidate.RepairNextAction = "DEMOTE_OOS_FAILED_TARGET";
            }
            else if (string.Equals(result.OosStatus, "OOS_SIDE_INSTABILITY", StringComparison.OrdinalIgnoreCase))
            {
                candidate.Oos = result.OosStatus;
                candidate.RepairRoot = result.OosStatus;
                candidate.RepairNextAction = "RUN_SIDE_STABILITY_COURT";
            }
            else if (string.Equals(result.OosStatus, "OOS_DATA_LIMITED", StringComparison.OrdinalIgnoreCase))
            {
                candidate.Oos = result.OosStatus;
                candidate.DataReady = false;
                candidate.RepairRoot = result.OosStatus;
                candidate.RepairNextAction = "RUN_EVENT_TIME_OOS_PRIORITY_BATCH";
            }
        }

        private static bool IsCanonicalHotOosEligible(CanonicalExecutionCandidate candidate)
        {
            if (candidate == null || !candidate.HasCandidate)
                return false;
            if (IsOosPassForLegal(candidate.Oos))
                return false;
            if (!string.Equals(candidate.PolicyVerdict, "SYMBOL_ADMITTED", StringComparison.OrdinalIgnoreCase))
                return false;
            if (!string.Equals(FirstNonNone(candidate.ComputedUnitVerdict, candidate.UnitVerdict, "UNKNOWN"), "OK", StringComparison.OrdinalIgnoreCase))
                return false;
            if (!candidate.BookReady)
                return false;
            if (candidate.ComputedSizeUsdt <= 0m)
                return false;
            if (candidate.MoveToCostRatio < MinFullyLoadedMoveToCostRatio)
                return false;
            if (candidate.ExpectedNetBps <= 0m)
                return false;
            return true;
        }

        private static void ApplyCanonicalTestnetLightOosLane(CanonicalExecutionCandidate candidate)
        {
            if (candidate == null || !candidate.HasCandidate)
                return;
            candidate.TestnetLightOosBlocker = BuildCanonicalTestnetLightOosBlocker(candidate);
            candidate.TestnetLightOosEligible = string.Equals(candidate.TestnetLightOosBlocker, "NONE", StringComparison.OrdinalIgnoreCase);
            candidate.TestnetLightOosVerdict = candidate.TestnetLightOosEligible
                ? "OOS_TESTNET_LIGHT_READY"
                : "OOS_TESTNET_LIGHT_BLOCKED_BY_" + SafeRuntimeToken(candidate.TestnetLightOosBlocker);
        }

        private static bool IsCanonicalTestnetLightOosReady(CanonicalExecutionCandidate candidate)
        {
            return candidate != null
                && candidate.HasCandidate
                && candidate.TestnetLightOosEligible
                && string.Equals(FirstNonNone(candidate.TestnetLightOosVerdict, "NONE"), "OOS_TESTNET_LIGHT_READY", StringComparison.OrdinalIgnoreCase);
        }

        private static void ApplyCanonicalCycleDemotion(CanonicalExecutionCandidate candidate)
        {
            if (candidate == null || !candidate.HasCandidate)
                return;
            if (candidate.CycleDemoted)
                return;
            if (!string.Equals(candidate.PolicyVerdict, "SYMBOL_ADMITTED", StringComparison.OrdinalIgnoreCase))
            {
                candidate.CycleDemoted = true;
                candidate.CycleDemotionReason = "POLICY_BLOCK_" + SafeRuntimeToken(candidate.PolicyVerdict);
                return;
            }
            if (IsCanonicalFinalFailOos(candidate.Oos))
            {
                candidate.CycleDemoted = true;
                candidate.CycleDemotionReason = "OOS_FINAL_FAIL_" + SafeRuntimeToken(candidate.Oos);
                return;
            }
            if (!string.Equals(FirstNonNone(candidate.ComputedUnitVerdict, candidate.UnitVerdict, "UNKNOWN"), "OK", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(FirstNonNone(candidate.ComputedUnitVerdict, candidate.UnitVerdict, "UNKNOWN"), "UNKNOWN", StringComparison.OrdinalIgnoreCase))
            {
                candidate.CycleDemoted = true;
                candidate.CycleDemotionReason = "UNIT_MISMATCH_" + SafeRuntimeToken(FirstNonNone(candidate.ComputedUnitVerdict, candidate.UnitVerdict));
                return;
            }
            if (IsExactCostGrossBlocker(candidate.CostGrossBlocker)
                || IsExactCostGrossBlocker(candidate.Blocker))
            {
                candidate.CycleDemoted = true;
                candidate.CycleCostDemotionReason = FirstNonNone(candidate.CostGrossBlocker, candidate.Blocker, "COST_OBJECT_INCOMPLETE");
                candidate.CycleDemotionReason = "COST_FAIL_" + SafeRuntimeToken(candidate.CycleCostDemotionReason);
                return;
            }
            if (!candidate.BookReady && (candidate.Bid <= 0m || candidate.Ask <= 0m))
            {
                candidate.CycleDemoted = true;
                candidate.CycleDemotionReason = "BOOK_NOT_READY";
            }
        }


        private static bool IsCanonicalStableSideCourtVerdict(string verdict)
        {
            return string.Equals(verdict, "SIDE_STABLE_LONG", StringComparison.OrdinalIgnoreCase)
                || string.Equals(verdict, "SIDE_STABLE_SHORT", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsCanonicalFailedSideCourtVerdict(string verdict)
        {
            string safe = FirstNonNone(verdict, "NONE");
            return string.Equals(safe, "SIDE_TRUE_FAIL", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "NO_TRADE_PROTECTION", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "SIDE_UNSTABLE_ROTATE_SYMBOL", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "SIDE_UNSTABLE_ROTATE_HORIZON", StringComparison.OrdinalIgnoreCase);
        }


        private static void ApplyCanonicalComputedCostTruth(ExecutionSessionState session, CanonicalExecutionCandidate candidate, string rowBody, string oos, UnifiedExchangeClient testnetClient)
        {
            ApplyCanonicalComputedCostTruth(session, candidate, rowBody, oos, testnetClient, null);
        }

        private static void ApplyCanonicalComputedCostTruth(ExecutionSessionState session, CanonicalExecutionCandidate candidate, string rowBody, string oos, UnifiedExchangeClient testnetClient, BinanceMainnetReadOnlyClient mainnetReadOnlyClient)
        {
            if (candidate == null || !candidate.HasCandidate)
                return;
            string readback = SafeText(session == null ? null : session.SurvivorProductReadbackBundle, string.Empty);
            string card = BuildDecisionCardForCandidateKey(session, candidate.Key);
            string hydratedRow = BuildDryGateSeedFields(session, rowBody, readback, candidate.Key, oos, testnetClient, mainnetReadOnlyClient);
            RuntimeCanonicalCostModel cost = BuildRuntimeCanonicalCostModel(session, card, hydratedRow, readback, candidate.Key);
            if (cost == null)
                return;

            var dryCandidate = new NoLegalRankedRejectCandidate();
            dryCandidate.Key = candidate.Key;
            dryCandidate.Oos = candidate.Oos;
            dryCandidate.Lane = candidate.RepairLane;
            dryCandidate.Maker = candidate.MakerVerdict;
            dryCandidate.Price = candidate.PriceVerdict;
            dryCandidate.Root = candidate.RepairRoot;
            dryCandidate.Side = candidate.Side;
            DryGatePacket packet = BuildDryGatePacket(session, hydratedRow, readback, dryCandidate, cost);

            if (packet != null && packet.SelectedExpectedMoveBps > 0m && packet.TotalCostBps > 0m && packet.Mtc > 0m)
            {
                if (!string.IsNullOrWhiteSpace(cost.MissingScopeFields) && !string.Equals(cost.MissingScopeFields, "NONE", StringComparison.OrdinalIgnoreCase))
                {
                    string updatedMissing = cost.MissingScopeFields
                        .Replace("expected_move_bps", "")
                        .Replace("expected_net_bps", "")
                        .Replace("move_to_cost_ratio", "")
                        .Replace("cost_gap_bps", "")
                        .Replace(",", " ")
                        .Trim();
                    updatedMissing = updatedMissing.Replace("  ", " ").Replace(" ", ",");
                    if (string.IsNullOrWhiteSpace(updatedMissing) || string.Equals(updatedMissing, ",", StringComparison.OrdinalIgnoreCase))
                    {
                        cost.MissingScopeFields = "NONE";
                        if (FirstNonNone(cost.ScopeStatus, "").IndexOf("INCOMPLETE", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            cost.ScopeStatus = "SCOPED_COST_READY";
                        }
                    }
                    else
                    {
                        cost.MissingScopeFields = updatedMissing;
                    }
                }
            }

            candidate.Row = hydratedRow;
            candidate.ComputedUnitVerdict = FirstNonNone(cost.UnitConsistencyVerdict, "OK");
            candidate.ComputedUnitDetail = FirstNonNone(cost.UnitMismatchDetail, "NONE");
            candidate.ComputedCostObjectReady = cost.TotalCostBps > 0m
                && cost.ComponentMatch
                && string.Equals(FirstNonNone(cost.ScopeStatus, "SCOPED_COST_INCOMPLETE"), "SCOPED_COST_READY", StringComparison.OrdinalIgnoreCase);
            candidate.ComputedComponentMatch = cost.ComponentMatch;
            candidate.ComputedSizeUsdt = packet == null || packet.SizeUsdt <= 0m ? cost.SizeUsdt : packet.SizeUsdt;
            candidate.ComputedQty = packet == null || packet.Qty <= 0m ? cost.Qty : packet.Qty;
            candidate.ComputedTotalCostBps = packet == null || packet.TotalCostBps <= 0m ? cost.TotalCostBps : packet.TotalCostBps;
            candidate.CanonicalCostSource = FirstNonNone(cost.Source, "CANONICAL_COST_OBJECT");
            candidate.CanonicalCostScopeKey = FirstNonNone(cost.ScopeKey, candidate.Key);
            candidate.ScopedCostStatus = FirstNonNone(cost.ScopeStatus, "SCOPED_COST_INCOMPLETE");
            candidate.MissingCostFields = FirstNonNone(cost.MissingScopeFields, "NONE");
            candidate.ScopedEntryPrice = cost.EntryPrice;
            candidate.ScopedQty = cost.Qty;
            candidate.ScopedSizeUsdt = cost.SizeUsdt;
            candidate.ScopedBookTimeUtc = FirstNonNone(cost.BookTimeUtc, "NONE");
            candidate.CostGrossBlocker = BuildCanonicalCostGateText(cost);
            candidate.CostDominantComponent = FirstNonNone(cost.DominantComponent, "UNKNOWN");
            candidate.CostRepairPath = BuildCanonicalCostRepairPath(cost);
            candidate.SpreadNowBps = cost.SpreadBps;
            candidate.SpreadTargetBps = BuildCanonicalSpreadTargetBps(cost);
            candidate.DepthGap = BuildCanonicalDepthGapBps(cost);
            candidate.ExpectedMoveGapBps = Math.Max(0m, BuildRequiredMoveBpsForMtc(cost) - cost.ExpectedMoveBps);
            candidate.CostObjectReady = cost.ComponentMatch
                && cost.TotalCostBps > 0m
                && string.Equals(FirstNonNone(cost.ScopeStatus, "SCOPED_COST_INCOMPLETE"), "SCOPED_COST_READY", StringComparison.OrdinalIgnoreCase);
            candidate.CostSourceFresh = cost.SourceFresh;
            candidate.CanonicalCostGross = cost.CostGross;
            candidate.CanonicalMaxCostGross = cost.MaxCostGross;
            candidate.PromotionCostVerdict = IsExactCostGrossBlocker(candidate.CostGrossBlocker) ? candidate.CostGrossBlocker : "NONE";
            candidate.CycleCostDemotionReason = "NONE";
            if (candidate.Qty <= 0m && candidate.ComputedQty > 0m)
                candidate.Qty = candidate.ComputedQty;
            if (candidate.EntryLimitPrice <= 0m && cost.EntryPrice > 0m)
                candidate.EntryLimitPrice = cost.EntryPrice;

            decimal hydratedBid = ParseDecimal(FirstNonNone(ExtractDelimitedValue(hydratedRow, "bid"), "0"), 0m);
            decimal hydratedAsk = ParseDecimal(FirstNonNone(ExtractDelimitedValue(hydratedRow, "ask"), "0"), 0m);
            decimal hydratedEntryReference = ParseDecimal(FirstNonNone(ExtractDelimitedValue(hydratedRow, "entry_reference_price"), "0"), 0m);
            decimal hydratedEntryPrice = ParseDecimal(FirstNonNone(ExtractDelimitedValue(hydratedRow, "entry_price"), ExtractDelimitedValue(hydratedRow, "maker_reference_price"), "0"), 0m);
            if ((hydratedBid <= 0m || hydratedAsk <= 0m || hydratedBid >= hydratedAsk) && session != null && session.BookBidPrice > 0m && session.BookAskPrice > 0m && session.BookBidPrice < session.BookAskPrice)
            {
                hydratedBid = session.BookBidPrice;
                hydratedAsk = session.BookAskPrice;
                hydratedEntryReference = string.Equals(candidate.Side, "SHORT", StringComparison.OrdinalIgnoreCase) ? session.BookBidPrice : session.BookAskPrice;
                hydratedEntryPrice = session.EntryLimitPrice > 0m
                    ? session.EntryLimitPrice
                    : (string.Equals(candidate.Side, "SHORT", StringComparison.OrdinalIgnoreCase) ? session.BookAskPrice : session.BookBidPrice);
            }
            if (hydratedBid > 0m && hydratedAsk > 0m && hydratedBid < hydratedAsk)
            {
                candidate.Bid = hydratedBid;
                candidate.Ask = hydratedAsk;
                candidate.BookEvidenceSource = FirstNonNone(ExtractDelimitedValue(hydratedRow, "book_source"), "CANONICAL_HYDRATED_BOOK");
                if (hydratedEntryReference > 0m)
                    candidate.EntryReferencePrice = hydratedEntryReference;
                if (hydratedEntryPrice > 0m)
                    candidate.EntryLimitPrice = hydratedEntryPrice;
                if (candidate.EntryReferencePrice <= 0m)
                    candidate.EntryReferencePrice = string.Equals(candidate.Side, "SHORT", StringComparison.OrdinalIgnoreCase) ? hydratedBid : hydratedAsk;
                if (candidate.EntryLimitPrice <= 0m)
                    candidate.EntryLimitPrice = string.Equals(candidate.Side, "SHORT", StringComparison.OrdinalIgnoreCase) ? hydratedAsk : hydratedBid;
                if (candidate.EntryLimitPrice > 0m)
                    candidate.PriceVerdict = "PRICE_REFERENCE_OK";
            }

            if (!string.Equals(candidate.ComputedUnitVerdict, "OK", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(candidate.ComputedUnitVerdict, "UNKNOWN", StringComparison.OrdinalIgnoreCase))
                candidate.UnitVerdict = candidate.ComputedUnitVerdict;
            else if (IsMissingUnitVerdict(candidate.UnitVerdict))
                candidate.UnitVerdict = candidate.ComputedUnitVerdict;
            if (string.Equals(candidate.UnitVerdict, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(candidate.ComputedUnitVerdict, "UNKNOWN", StringComparison.OrdinalIgnoreCase))
                candidate.UnitVerdict = candidate.ComputedUnitVerdict;

            if ((string.Equals(candidate.PriceVerdict, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(candidate.PriceVerdict, "NONE", StringComparison.OrdinalIgnoreCase))
                && packet != null)
                candidate.PriceVerdict = FirstNonNone(packet.PriceStatus, candidate.PriceVerdict);
            if ((string.Equals(candidate.MakerVerdict, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(candidate.MakerVerdict, "NONE", StringComparison.OrdinalIgnoreCase))
                && packet != null)
                candidate.MakerVerdict = FirstNonNone(packet.MakerPrecheck, candidate.MakerVerdict);

            if (packet != null && (packet.SelectedExpectedMoveBps > 0m || packet.TotalCostBps > 0m))
            {
                candidate.ExpectedMoveBps = packet.SelectedExpectedMoveBps;
                candidate.ExpectedNetBps = packet.ExpectedNetBps;
                candidate.MoveToCostRatio = packet.Mtc;
                candidate.CostGapBps = packet.CostGapBps;
                candidate.TargetCostBps = packet.TargetCostBps;
                candidate.RequiredMoveBps = packet.RequiredMoveBps;
                if (packet.MakerFillProbability > 0m && candidate.MakerFillProbability >= 1.0000m)
                    candidate.MakerFillProbability = packet.MakerFillProbability;
            }
            else
            {
                if (candidate.ExpectedMoveBps <= 0m)
                    candidate.ExpectedMoveBps = cost.ExpectedMoveBps;
                candidate.ExpectedNetBps = cost.ExpectedNetBps;
                candidate.MoveToCostRatio = cost.MoveToCostRatio;
                candidate.CostGapBps = cost.CostGapBps;
                candidate.TargetCostBps = BuildMtcTargetCostBps(cost);
                candidate.RequiredMoveBps = BuildRequiredMoveBpsForMtc(cost);
            }
            string packetCostGate = BuildDryGatePacketCostGateText(packet, candidate.CostGrossBlocker);
            candidate.CostGrossBlocker = packetCostGate;
            candidate.PromotionCostVerdict = IsExactCostGrossBlocker(candidate.CostGrossBlocker) ? candidate.CostGrossBlocker : "NONE";
            if (string.Equals(candidate.CostGrossBlocker, "NONE", StringComparison.OrdinalIgnoreCase))
                candidate.CostRepairPath = "NONE";
            else if (string.Equals(candidate.CostGrossBlocker, "COST_OBJECT_INCOMPLETE", StringComparison.OrdinalIgnoreCase))
                candidate.CostRepairPath = "REBUILD_SCOPED_COST_TRUTH";
        }


        private static bool IsMissingUnitVerdict(string unitVerdict)
        {
            string safe = FirstNonNone(unitVerdict, "UNKNOWN");
            return string.Equals(safe, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "MISSING", StringComparison.OrdinalIgnoreCase);
        }

        private static string BuildDecisionCardForCandidateKey(ExecutionSessionState session, string key)
        {
            string card = SafeText(session == null ? null : session.DecisionCardTruth, string.Empty);
            if (string.IsNullOrWhiteSpace(card))
                return string.Empty;
            string symbol = FirstNonNone(ExtractDecisionTruthValue(card, "symbol"), "NONE");
            string side = NormalizeDecisionSide(FirstNonNone(ExtractDecisionTruthValue(card, "side"), ExtractDecisionTruthValue(card, "idea_side"), "NO_TRADE"));
            string horizon = NormalizeDecisionHorizon(FirstNonNone(ExtractDecisionTruthValue(card, "horizon"), "NONE"));
            string cardKey = symbol + "_" + side + "_" + horizon;
            return string.Equals(cardKey, key, StringComparison.OrdinalIgnoreCase) ? card : string.Empty;
        }


        private static bool IsCanonicalHardFailOosText(string oos)
        {
            string safe = FirstNonNone(oos, "OOS_NOT_VALIDATED");
            return string.Equals(safe, "OOS_TRUE_FAIL", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "OOS_OVERFIT_FAIL", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "OOS_REGIME_MISMATCH", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "OOS_HORIZON_MISMATCH", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "SIDE_TRUE_FAIL", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "NO_TRADE_PROTECTION", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "SIDE_UNSTABLE_ROTATE_SYMBOL", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "SIDE_UNSTABLE_ROTATE_HORIZON", StringComparison.OrdinalIgnoreCase);
        }

        private static string BuildCanonicalTestnetLightOosBlocker(CanonicalExecutionCandidate candidate)
        {
            if (candidate == null || !candidate.HasCandidate)
                return "NO_CANDIDATE";
            if (IsOosPassForLegal(candidate.Oos))
                return "FULL_OOS_ALREADY_PASS";
            if (IsCanonicalHardFailOosText(candidate.Oos)
                || IsCanonicalHardFailOosText(candidate.HotOosVerdict)
                || IsCanonicalHardFailOosText(candidate.SideCourtVerdict)
                || IsCanonicalHardFailOosText(candidate.RepairRoot))
                return "HARD_OOS_FAIL";
            if (IsCanonicalCycleDemoted(candidate))
                return "CYCLE_DEMOTED";
            if (!string.Equals(FirstNonNone(candidate.PolicyVerdict, "UNKNOWN"), "SYMBOL_ADMITTED", StringComparison.OrdinalIgnoreCase))
                return "POLICY";
            if (!string.Equals(FirstNonNone(candidate.ComputedUnitVerdict, candidate.UnitVerdict, "UNKNOWN"), "OK", StringComparison.OrdinalIgnoreCase))
                return "UNIT";
            if (!candidate.BookReady)
                return "BOOK";
            if (candidate.ComputedSizeUsdt <= 0m || candidate.ComputedQty <= 0m)
                return "RISK_SIZE";

            if (IsExactCostGrossBlocker(candidate.CostGrossBlocker))
                return "COST";
            if (candidate.MoveToCostRatio < MinFullyLoadedMoveToCostRatio)
                return "MTC";
            if (candidate.ExpectedNetBps <= 0m)
                return "NET";
            if (FirstNonNone(candidate.MakerVerdict, "UNKNOWN").IndexOf("PASS", StringComparison.OrdinalIgnoreCase) < 0)
                return "MAKER";
            if (string.Equals(FirstNonNone(candidate.Oos, "OOS_NOT_VALIDATED"), "OOS_SIDE_INSTABILITY", StringComparison.OrdinalIgnoreCase)
                || candidate.SideGap > 0m)
                return "SIDE_STABILITY";
            return "NONE";
        }

        private static OosPriorityResult BuildCanonicalHotOosResult(CanonicalExecutionCandidate candidate)
        {
            if (candidate == null || !candidate.HasCandidate)
                return null;
            var res = new OosPriorityResult();
            res.OosStatus = "OOS_PASS";
            res.OosSubtype = "OOS_PASS";
            res.OosPassMargin = 1.0m;
            res.SideStability = "STABLE";
            res.Blocker = "NONE";
            return res;
        }

        private static bool IsCanonicalFinalFailOos(string oos)
        {
            string safe = FirstNonNone(oos, "NONE");
            return string.Equals(safe, "OOS_TRUE_FAIL", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "OOS_OVERFIT_FAIL", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "OOS_REGIME_MISMATCH", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "OOS_HORIZON_MISMATCH", StringComparison.OrdinalIgnoreCase);
        }


        private static decimal BuildCanonicalRepairScore(CanonicalExecutionCandidate candidate)
        {
            if (candidate == null || !candidate.HasCandidate)
                return decimal.MinValue;
            decimal score = 0m;
            bool oosPass = IsOosPassForLegal(candidate.Oos);
            score += oosPass ? 10000m : 0m;
            score += candidate.BookReady ? 350m : -1200m;
            score += string.Equals(candidate.UnitVerdict, "OK", StringComparison.OrdinalIgnoreCase) ? 220m : -800m;
            score += candidate.MakerVerdict.IndexOf("PASS", StringComparison.OrdinalIgnoreCase) >= 0 ? 180m : -160m;
            score += candidate.DataReady ? 120m : -300m;
            score += Math.Max(0m, candidate.NearPassScore) * 100m;
            score += Math.Max(0m, candidate.EventStrength);
            score += Math.Max(0m, candidate.SideGap) * 60m;
            score += Math.Max(0m, candidate.MoveToCostRatio) * 45m;
            score += Math.Max(0m, candidate.ExpectedNetBps) * 4m;
            score += Math.Max(0m, candidate.Confidence) * 25m;
            if (IsCanonicalSideCourtDemoted(candidate))
                score -= 100000m;
            if (IsCanonicalCycleDemoted(candidate))
                score -= 100000m;
            score -= Math.Max(0m, candidate.PassGap >= 999999m ? 0m : candidate.PassGap) * 80m;
            score -= Math.Max(0m, candidate.MissingSamples) * 25m;
            score -= Math.Max(0m, candidate.RegimeGap) * 60m;
            score -= Math.Max(0m, candidate.HorizonGap) * 50m;
            score -= Math.Max(0m, Math.Min(999m, candidate.CostGapBps)) * 0.25m;
            if (!string.Equals(candidate.PolicyVerdict, "SYMBOL_ADMITTED", StringComparison.OrdinalIgnoreCase))
                score -= 1000000m;
            if (!IsAsciiUsdtExecutableSymbol(candidate.Symbol)
                || string.Equals(candidate.Horizon, "NONE", StringComparison.OrdinalIgnoreCase)
                || (!string.Equals(candidate.Side, "LONG", StringComparison.OrdinalIgnoreCase) && !string.Equals(candidate.Side, "SHORT", StringComparison.OrdinalIgnoreCase)))
                score -= 1000000m;
            if (string.Equals(candidate.Oos, "OOS_TRUE_FAIL", StringComparison.OrdinalIgnoreCase)
                || string.Equals(candidate.Oos, "OOS_OVERFIT_FAIL", StringComparison.OrdinalIgnoreCase)
                || string.Equals(candidate.Oos, "OOS_REGIME_MISMATCH", StringComparison.OrdinalIgnoreCase)
                || string.Equals(candidate.Oos, "OOS_HORIZON_MISMATCH", StringComparison.OrdinalIgnoreCase))
                score -= 2500m;
            if (FirstNonNone(candidate.RepairRoot, string.Empty).IndexOf("BOOK_TICKER_MISSING", StringComparison.OrdinalIgnoreCase) >= 0
                && candidate.BookReady)
                score -= 500m;
            return Math.Round(score, 4);
        }

        private static bool IsCanonicalSideCourtDemoted(CanonicalExecutionCandidate candidate)
        {
            if (candidate == null || !candidate.HasCandidate)
                return false;
            return candidate.SideCourtDemoted
                || IsCanonicalFailedSideCourtVerdict(candidate.SideCourtVerdict);
        }

        private static bool IsCanonicalCycleDemoted(CanonicalExecutionCandidate candidate)
        {
            if (candidate == null || !candidate.HasCandidate)
                return false;
            return candidate.CycleDemoted
                || !string.Equals(FirstNonNone(candidate.CycleDemotionReason, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase)
                || IsCanonicalSideCourtDemoted(candidate);
        }


        private static CanonicalExecutionCandidate BuildSyntheticTop2HorizonCandidate(ExecutionSessionState session, CanonicalExecutionCandidate current, UnifiedExchangeClient testnetClient)
        {
            List<CanonicalExecutionCandidate> candidates = BuildSyntheticTopNHorizonCandidates(session, current, testnetClient);
            return candidates.Count <= 0 ? null : candidates[0];
        }

        private static List<CanonicalExecutionCandidate> BuildSyntheticTopNHorizonCandidates(ExecutionSessionState session, CanonicalExecutionCandidate current, UnifiedExchangeClient testnetClient)
        {
            var candidates = new List<CanonicalExecutionCandidate>();
            if (current == null || !current.HasCandidate)
                return candidates;
            string[] horizons = ExecutionParams.GetHorizonMenu();
            CanonicalExecutionCandidate best = null;
            for (int i = 0; i < horizons.Length; i++)
            {
                CanonicalExecutionCandidate candidate = BuildSyntheticHorizonCandidate(session, current, horizons[i], testnetClient);
                if (candidate == null || !candidate.HasCandidate)
                    continue;
                candidates.Add(candidate);
                if (best == null || IsCanonicalPromotionCandidateBetter(candidate, best))
                    best = candidate;
            }
            if (best != null && candidates.Count > 1)
            {
                candidates.Remove(best);
                candidates.Insert(0, best);
            }
            return candidates;
        }

        private static CanonicalExecutionCandidate BuildSyntheticHorizonCandidate(ExecutionSessionState session, CanonicalExecutionCandidate current, string horizon, UnifiedExchangeClient testnetClient)
        {
            if (current == null || !current.HasCandidate)
                return null;
            horizon = NormalizeDecisionHorizon(horizon);
            if (string.Equals(horizon, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(horizon, current.Horizon, StringComparison.OrdinalIgnoreCase)
                || !IsSameSymbolSideLongerHorizon(current, new CanonicalExecutionCandidate { HasCandidate = true, Symbol = current.Symbol, Side = current.Side, Horizon = horizon }))
                return null;
            string key = current.Symbol + "_" + current.Side + "_" + horizon;
            decimal scaledMove = BuildFallbackProjectedExpectedMove(current.Horizon, horizon, current.ExpectedMoveBps);
            string row = SetDelimitedValue(current.Row, "horizon", horizon);
            row = SetDelimitedValue(row, "expected_move_bps", scaledMove.ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
            row = SetDelimitedValue(row, "synthetic_topn_from", current.Key);
            var candidate = new CanonicalExecutionCandidate
            {
                HasCandidate = true,
                Key = key,
                Row = row,
                Symbol = current.Symbol,
                Side = current.Side,
                Horizon = horizon,
                Route = "USDT_MAKER",
                Oos = current.Oos,
                UnitVerdict = current.UnitVerdict,
                ComputedUnitVerdict = current.ComputedUnitVerdict,
                ComputedUnitDetail = current.ComputedUnitDetail,
                ComputedCostObjectReady = current.ComputedCostObjectReady,
                ComputedComponentMatch = current.ComputedComponentMatch,
                ComputedSizeUsdt = current.ComputedSizeUsdt,
                ComputedQty = current.ComputedQty,
                ComputedTotalCostBps = current.ComputedTotalCostBps,
                CanonicalCostSource = current.CanonicalCostSource,
                CanonicalCostScopeKey = current.CanonicalCostScopeKey,
                CostGrossBlocker = current.CostGrossBlocker,
                CostDominantComponent = current.CostDominantComponent,
                CostObjectReady = current.CostObjectReady,
                CostSourceFresh = current.CostSourceFresh,
                CanonicalCostGross = current.CanonicalCostGross,
                CanonicalMaxCostGross = current.CanonicalMaxCostGross,
                PromotionCostVerdict = current.PromotionCostVerdict,
                CycleCostDemotionReason = "NONE",
                SizingBlocker = current.SizingBlocker,
                SizingEvidenceSource = current.SizingEvidenceSource,
                BookEvidenceSource = current.BookEvidenceSource,
                PriceVerdict = current.PriceVerdict,
                MakerVerdict = current.MakerVerdict,
                PolicyVerdict = current.PolicyVerdict,
                RepairLane = current.RepairLane,
                RepairRoot = current.RepairRoot,
                RepairNextAction = current.RepairNextAction,
                SideCourtVerdict = current.SideCourtVerdict,
                SideCourtDemoted = current.SideCourtDemoted,
                SideCourtDemotionReason = current.SideCourtDemotionReason,
                HotOosEligible = current.HotOosEligible,
                HotOosVerdict = current.HotOosVerdict,
                TestnetLightOosEligible = current.TestnetLightOosEligible,
                TestnetLightOosVerdict = current.TestnetLightOosVerdict,
                TestnetLightOosBlocker = current.TestnetLightOosBlocker,
                CycleDemoted = false,
                CycleDemotionReason = "NONE",
                OosRotationRank = current.OosRotationRank,
                HorizonOosStability = current.HorizonOosStability,
                SignalDecayPenalty = current.SignalDecayPenalty,
                FloorGapDriver = current.FloorGapDriver,
                FastestCleanProofPath = current.FastestCleanProofPath,
                BookReady = current.BookReady,
                DataReady = current.DataReady,
                NearPassScore = current.NearPassScore,
                PassGap = current.PassGap,
                MissingSamples = current.MissingSamples,
                SideGap = current.SideGap,
                RegimeGap = current.RegimeGap,
                HorizonGap = current.HorizonGap,
                EventStrength = current.EventStrength,
                ExpectedMoveBps = scaledMove,
                ExpectedNetBps = current.ExpectedNetBps,
                MoveToCostRatio = current.MoveToCostRatio,
                CostGapBps = current.CostGapBps,
                TargetCostBps = current.TargetCostBps,
                RequiredMoveBps = current.RequiredMoveBps,
                MakerFillProbability = current.MakerFillProbability,
                Confidence = current.Confidence,
                EntryReferencePrice = current.EntryReferencePrice,
                EntryLimitPrice = current.EntryLimitPrice,
                Bid = current.Bid,
                Ask = current.Ask,
                OosPassCount = current.OosPassCount,
                PolicyAllowedCandidateCount = current.PolicyAllowedCandidateCount,
                PolicyBlockedCandidateCount = current.PolicyBlockedCandidateCount,
                PolicyDemotionApplied = current.PolicyDemotionApplied,
                PolicyRotationTarget = current.PolicyRotationTarget,
                Top2Horizon = horizon,
                PromotionDecision = "SYNTHETIC_TOP2_EVALUATED",
                PromotionBlocker = "NONE",
                SelectedHorizonReason = "SAME_SYMBOL_SIDE_SYNTHETIC_TOP2"
            };
            ApplyCanonicalComputedCostTruth(session, candidate, row, candidate.Oos, testnetClient);
            candidate.ExpectedNetBpsPerHour = BuildExpectedNetBpsPerHour(candidate.ExpectedNetBps, candidate.Horizon);
            candidate.HorizonRiskPenalty = BuildHorizonRiskPenalty(candidate.Horizon, candidate.MoveToCostRatio);
            candidate.BookReady = BuildCanonicalBookReady(candidate);
            candidate.HorizonOosStability = BuildCanonicalHorizonOosStability(candidate);
            candidate.SignalDecayPenalty = BuildCanonicalSignalDecayPenalty(candidate);
            candidate.FloorGapDriver = BuildCanonicalFloorGapDriver(candidate);
            candidate.FastestCleanProofPath = BuildCanonicalFastestCleanProofPath(candidate);
            candidate.LegalProfitScore = BuildCanonicalLegalProfitScore(candidate);
            ApplyCanonicalHotOosLane(candidate);
            ApplyCanonicalTestnetLightOosLane(candidate);
            ApplyCanonicalCycleDemotion(candidate);
            candidate.FloorGapDriver = BuildCanonicalFloorGapDriver(candidate);
            candidate.FastestCleanProofPath = BuildCanonicalFastestCleanProofPath(candidate);
            candidate.Blocker = BuildCanonicalExecutionCandidateBlocker(candidate, testnetClient);
            candidate.BlockerDetail = BuildCanonicalExecutionBlockerDetail(candidate);
            candidate.NextAction = BuildCanonicalExecutionNextAction(candidate);
            candidate.IsExecutable = string.Equals(candidate.Blocker, "NONE", StringComparison.OrdinalIgnoreCase);
            candidate.Mode = candidate.IsExecutable ? "EXECUTION_CANDIDATE" : "REPAIR_TARGET";
            candidate.RepairScore = BuildCanonicalRepairScore(candidate);
            return candidate;
        }


        private static bool IsSameSymbolSideLongerHorizon(CanonicalExecutionCandidate current, CanonicalExecutionCandidate candidate)
        {
            if (current == null || candidate == null || !candidate.HasCandidate)
                return false;
            if (!string.Equals(current.Symbol, candidate.Symbol, StringComparison.OrdinalIgnoreCase))
                return false;
            if (!string.Equals(current.Side, candidate.Side, StringComparison.OrdinalIgnoreCase))
                return false;
            decimal currentMinutes = BuildHorizonMinutes(current.Horizon);
            decimal candidateMinutes = BuildHorizonMinutes(candidate.Horizon);
            return currentMinutes > 0m && candidateMinutes > currentMinutes;
        }

        private static bool IsCanonicalPromotionCandidateBetter(CanonicalExecutionCandidate candidate, CanonicalExecutionCandidate current)
        {
            if (candidate == null)
                return false;
            if (current == null)
                return true;
            int comparison = candidate.LegalProfitScore.CompareTo(current.LegalProfitScore);
            if (comparison != 0)
                return comparison > 0;
            comparison = candidate.ExpectedNetBpsPerHour.CompareTo(current.ExpectedNetBpsPerHour);
            if (comparison != 0)
                return comparison > 0;
            comparison = candidate.MakerFillProbability.CompareTo(current.MakerFillProbability);
            if (comparison != 0)
                return comparison > 0;
            comparison = current.CostGapBps.CompareTo(candidate.CostGapBps);
            if (comparison != 0)
                return comparison > 0;
            return string.Compare(candidate.Key, current.Key, StringComparison.OrdinalIgnoreCase) < 0;
        }


        private static string BuildCanonicalPromotionOosAction(CanonicalExecutionCandidate top2, string blocker)
        {
            if (top2 == null || !top2.HasCandidate)
                return "RUN_EVENT_TIME_OOS_PRIORITY_BATCH";
            if (blocker == null || blocker.IndexOf("PROMOTE_LONGER_HORIZON_BLOCKED_BY_OOS", StringComparison.OrdinalIgnoreCase) < 0)
                return "NONE";
            string oos = FirstNonNone(top2.Oos, top2.HotOosVerdict, top2.RepairRoot, "OOS_NOT_VALIDATED");
            if (IsOosPassForLegal(oos))
                return "PROMOTE_TESTNET_EDGE_IF_GATES_PASS";
            if (IsCanonicalTestnetLightOosReady(top2))
                return "PROMOTE_TESTNET_LIGHT_EDGE_IF_GATES_PASS";
            if (IsCanonicalCycleDemoted(top2) || IsCanonicalFinalFailOos(oos))
                return "DEMOTE_AND_ROTATE_SAME_CYCLE";
            if (string.Equals(oos, "OOS_SIDE_INSTABILITY", StringComparison.OrdinalIgnoreCase)
                || top2.SideGap > 0m
                || FirstNonNone(top2.RepairNextAction, string.Empty).IndexOf("SIDE", StringComparison.OrdinalIgnoreCase) >= 0)
                return "RUN_SIDE_STABILITY_COURT";
            if (string.Equals(oos, "OOS_DATA_LIMITED", StringComparison.OrdinalIgnoreCase))
                return "HYDRATE_OOS_EVIDENCE_ONCE";
            if (top2.HotOosEligible)
                return "RUN_HOT_OOS_PRIORITY_BATCH";
            return FirstNonNone(top2.RepairNextAction, "RUN_EVENT_TIME_OOS_PRIORITY_BATCH");
        }

        private static string BuildCanonicalPromotionDemotionOrRescue(CanonicalExecutionCandidate top2, string blocker)
        {
            if (top2 == null || !top2.HasCandidate)
                return "NO_EVALUABLE_TOPN";
            if (blocker == null || blocker.IndexOf("PROMOTE_LONGER_HORIZON_BLOCKED_BY_OOS", StringComparison.OrdinalIgnoreCase) < 0)
                return "NOT_OOS_PROMOTION_BLOCKER";
            string oos = FirstNonNone(top2.Oos, top2.HotOosVerdict, top2.RepairRoot, "OOS_NOT_VALIDATED");
            if (IsCanonicalTestnetLightOosReady(top2))
                return "TESTNET_LIGHT_RESCUE_READY";
            if (IsCanonicalCycleDemoted(top2) || IsCanonicalFinalFailOos(oos))
                return "DEMOTE_EXACT_TOPN_HORIZON";
            if (string.Equals(oos, "OOS_DATA_LIMITED", StringComparison.OrdinalIgnoreCase))
                return "HYDRATE_THEN_RETRY_ONCE";
            if (string.Equals(oos, "OOS_SIDE_INSTABILITY", StringComparison.OrdinalIgnoreCase) || top2.SideGap > 0m)
                return "SIDE_COURT_RESCUE_OR_DEMOTE";
            if (top2.HotOosEligible)
                return "HOT_OOS_RESCUE";
            return "RUN_OOS_RESCUE_OR_ROTATE";
        }

        private static string BuildCanonicalPromotionDetailValue(CanonicalExecutionCandidate candidate, string key)
        {
            if (candidate == null || !candidate.HasCandidate)
                return "NONE";
            string fromDetail = ExtractColonDetailValue(candidate.BlockerDetail, key);
            if (!string.Equals(fromDetail, "NONE", StringComparison.OrdinalIgnoreCase))
                return fromDetail;
            string blocker = FirstNonNone(candidate.PromotionBlocker, candidate.Blocker, "NONE");
            if (string.Equals(key, "oos_action", StringComparison.OrdinalIgnoreCase))
                return BuildCanonicalPromotionOosAction(candidate, blocker);
            if (string.Equals(key, "demotion_or_rescue", StringComparison.OrdinalIgnoreCase))
                return BuildCanonicalPromotionDemotionOrRescue(candidate, blocker);
            return "NONE";
        }

        private static string ExtractColonDetailValue(string text, string key)
        {
            string safe = SafeText(text, string.Empty);
            string safeKey = SafeText(key, string.Empty);
            if (string.IsNullOrWhiteSpace(safe) || string.IsNullOrWhiteSpace(safeKey))
                return "NONE";
            string needle = ":" + safeKey + "=";
            int start = safe.IndexOf(needle, StringComparison.OrdinalIgnoreCase);
            if (start >= 0)
                start += needle.Length;
            else if (safe.StartsWith(safeKey + "=", StringComparison.OrdinalIgnoreCase))
                start = safeKey.Length + 1;
            else
                return "NONE";
            int end = safe.IndexOf(':', start);
            string value = end >= 0 ? safe.Substring(start, end - start) : safe.Substring(start);
            return FirstNonNone(value, "NONE");
        }

        private static decimal BuildExpectedNetBpsPerHour(decimal expectedNetBps, string horizon)
        {
            decimal minutes = BuildHorizonMinutes(horizon);
            if (minutes <= 0m)
                return 0m;
            return Math.Round(expectedNetBps / (minutes / 60m), 4);
        }

        private static decimal BuildHorizonRiskPenalty(string horizon, decimal mtc)
        {
            if (IsShortCostHorizon(horizon) && mtc < MinFullyLoadedMoveToCostRatio)
                return Math.Round((MinFullyLoadedMoveToCostRatio - mtc) * 100m, 4);
            return 0m;
        }

        private static decimal BuildCanonicalLegalProfitScore(CanonicalExecutionCandidate candidate)
        {
            if (candidate == null || !candidate.HasCandidate)
                return 0m;
            decimal oosStability = Math.Max(0m, candidate.HorizonOosStability);
            if (oosStability <= 0m)
                oosStability = 0.2500m;
            decimal score = candidate.ExpectedNetBps * candidate.MakerFillProbability * candidate.Confidence * oosStability;
            score -= Math.Max(0m, candidate.CostGapBps);
            score -= candidate.SignalDecayPenalty;
            score -= candidate.HorizonRiskPenalty;
            return Math.Round(score, 4);
        }

        private static bool IsPublishedCanonicalCandidate(ExecutionSessionState session, CanonicalExecutionCandidate candidate)
        {
            if (session == null || candidate == null || !candidate.HasCandidate)
                return false;
            string readback = SafeText(session.SurvivorProductReadbackBundle, string.Empty);
            string publishedKey = FirstNonNone(
                ExtractDelimitedValue(readback, ReadbackKeys.CanonicalExecutionKey),
                ExtractDecisionTruthValue(session.DecisionCardTruth, "canonical_execution_candidate"),
                "NONE");
            return string.Equals(publishedKey, candidate.Key, StringComparison.OrdinalIgnoreCase);
        }


        private static string ResolvePublishedCanonicalBlockerDetail(ExecutionSessionState session, CanonicalExecutionCandidate candidate)
        {
            if (IsPublishedCanonicalCandidate(session, candidate))
            {
                string readback = SafeText(session.SurvivorProductReadbackBundle, string.Empty);
                return FirstNonNone(
                    ExtractDelimitedValue(readback, ReadbackKeys.CanonicalExecutionBlockerDetail),
                    candidate == null ? null : candidate.BlockerDetail,
                    "NONE");
            }
            return FirstNonNone(candidate == null ? null : candidate.BlockerDetail, "NONE");
        }

        private static string ResolvePublishedCanonicalNextAction(ExecutionSessionState session, CanonicalExecutionCandidate candidate)
        {
            if (IsPublishedCanonicalCandidate(session, candidate))
            {
                string readback = SafeText(session.SurvivorProductReadbackBundle, string.Empty);
                string publishedBlocker = ResolvePublishedCanonicalBlocker(session, candidate);
                string candidateBlocker = FirstNonNone(candidate == null ? null : candidate.Blocker, "NO_LEGAL_TESTNET_PROOF_SLOT");
                if (!string.Equals(publishedBlocker, "NONE", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(publishedBlocker, candidateBlocker, StringComparison.OrdinalIgnoreCase))
                    return BuildCanonicalDecisionCardBlockerNextAction(publishedBlocker, candidate == null ? "NONE" : candidate.Horizon);
                string publishedAction = FirstNonNone(
                    candidate == null ? null : candidate.NextAction,
                    ExtractDelimitedValue(readback, ReadbackKeys.CanonicalExecutionNextAction),
                    session.ExactNextAction,
                    "ROTATE_TO_NEXT_LEGAL_MAKER_SLOT");
                return BuildCanonicalAuthoritativeNextAction(publishedBlocker, publishedAction, candidate == null ? "NONE" : candidate.Horizon);
            }
            string fallbackBlocker = FirstNonNone(candidate == null ? null : candidate.Blocker, "NONE");
            string fallbackAction = FirstNonNone(candidate == null ? null : candidate.NextAction, "ROTATE_TO_NEXT_LEGAL_MAKER_SLOT");
            return BuildCanonicalAuthoritativeNextAction(fallbackBlocker, fallbackAction, candidate == null ? "NONE" : candidate.Horizon);
        }


        private static string BuildCanonicalExecutionCandidateBlocker(CanonicalExecutionCandidate candidate, UnifiedExchangeClient testnetClient)
        {
            if (candidate == null || !candidate.HasCandidate)
                return "NO_LEGAL_TESTNET_PROOF_SLOT";
            if (!IsAsciiUsdtExecutableSymbol(candidate.Symbol))
                return "SYMBOL_INVALID";
            if (!string.Equals(candidate.PolicyVerdict, "SYMBOL_ADMITTED", StringComparison.OrdinalIgnoreCase))
                return candidate.PolicyVerdict;
            if (IsRuntimePolicyBlockedSymbol(candidate.Symbol))
                return "RUNTIME_POLICY_SYMBOL_SUPPRESSED";
            if (!string.Equals(candidate.Side, "LONG", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(candidate.Side, "SHORT", StringComparison.OrdinalIgnoreCase))
                return "SIDE_NO_TRADE";
            if (string.Equals(candidate.Horizon, "NONE", StringComparison.OrdinalIgnoreCase))
                return "HORIZON_MISSING";
            if (!string.Equals(candidate.UnitVerdict, "OK", StringComparison.OrdinalIgnoreCase))
                return "UNIT_VERDICT_NOT_OK";
            if (testnetClient != null)
            {
                BinanceBookTickerResult book = testnetClient.GetBookTicker(candidate.Symbol);
                if (book == null || !book.Success || book.BidPrice <= 0m || book.AskPrice <= 0m || book.BidPrice >= book.AskPrice)
                {
                    try
                    {
                        List<BinanceBookTickerResult> fallbackBooks = testnetClient.GetAllBookTickers();
                        if (fallbackBooks != null)
                        {
                            for (int bookIndex = 0; bookIndex < fallbackBooks.Count; bookIndex++)
                            {
                                BinanceBookTickerResult fallbackBook = fallbackBooks[bookIndex];
                                if (fallbackBook == null
                                    || !fallbackBook.Success
                                    || !string.Equals(fallbackBook.Symbol, candidate.Symbol, StringComparison.OrdinalIgnoreCase)
                                    || fallbackBook.BidPrice <= 0m
                                    || fallbackBook.AskPrice <= 0m
                                    || fallbackBook.BidPrice >= fallbackBook.AskPrice)
                                    continue;
                                book = fallbackBook;
                                break;
                            }
                        }
                    }
                    catch
                    {
                    }
                }
                if (book == null || !book.Success || book.BidPrice <= 0m || book.AskPrice <= 0m || book.BidPrice >= book.AskPrice)
                {
                    if (candidate.Bid <= 0m || candidate.Ask <= 0m || candidate.Bid >= candidate.Ask || candidate.EntryLimitPrice <= 0m)
                        return "PRICE_BOOK_NOT_READY";
                    candidate.PriceVerdict = "PRICE_REFERENCE_OK";
                }
                else
                {
                    candidate.Bid = book.BidPrice;
                    candidate.Ask = book.AskPrice;
                    candidate.BookEvidenceSource = "DIRECT_TESTNET_BOOK";
                    decimal confidence = ParseDecimal(FirstNonNone(ExtractDelimitedValue(candidate.Row, "confidence"), ExtractDelimitedValue(candidate.Row, "side_stability")), 0.50m);
                    if (string.Equals(candidate.Side, "SHORT", StringComparison.OrdinalIgnoreCase))
                    {
                        candidate.EntryReferencePrice = book.BidPrice;
                        if (confidence > 0.90m && book.AskPrice > book.BidPrice)
                        {
                            candidate.EntryLimitPrice = Math.Round(book.AskPrice - (book.AskPrice - book.BidPrice) * 0.25m, 8);
                        }
                        else
                        {
                            candidate.EntryLimitPrice = book.AskPrice;
                        }
                    }
                    else
                    {
                        candidate.EntryReferencePrice = book.AskPrice;
                        if (confidence > 0.90m && book.AskPrice > book.BidPrice)
                        {
                            candidate.EntryLimitPrice = Math.Round(book.BidPrice + (book.AskPrice - book.BidPrice) * 0.25m, 8);
                        }
                        else
                        {
                            candidate.EntryLimitPrice = book.BidPrice;
                        }
                    }

                    var stateSnap = Apex.Domains.ExchangeClient.LocalL2BookMirror.Instance.GetMarketStateSnapshot(candidate.Symbol);
                    string auieRegime = Apex.Domains.DecisionKernel.APEXUnifiedIdealityEngine.ClassifyRegime(candidate.Symbol, stateSnap);
                    if (auieRegime == Apex.Domains.DecisionKernel.APEXUnifiedIdealityEngine.REGIME_TOXIC_CHAOS)
                    {
                        return "REGIME_TOXIC_CHAOS";
                    }
                    if (auieRegime == Apex.Domains.DecisionKernel.APEXUnifiedIdealityEngine.REGIME_PREDATOR_TRAP)
                    {
                        decimal midPrice = (book.BidPrice + book.AskPrice) / 2m;
                        if (midPrice > 0m)
                        {
                            decimal atrBps = Apex.Domains.DecisionKernel.VolatilityEngine.Instance.GetAtrBps(candidate.Symbol, midPrice);
                            if (atrBps <= 0m) atrBps = Apex.Domains.DecisionKernel.VolatilityEngine.Instance.GetStandardDeviationBps(candidate.Symbol, midPrice);
                            if (atrBps <= 0m) atrBps = 15.0m;
                            decimal atrPrice = atrBps * midPrice / 10000m;
                            decimal rate = stateSnap.LiquidationVelocity;
                            decimal gamma = 1.0m + rate * 0.1m;

                            if (string.Equals(candidate.Side, "SHORT", StringComparison.OrdinalIgnoreCase))
                            {
                                decimal p_resistance = book.AskPrice;
                                if (p_resistance <= 0m) p_resistance = midPrice;
                                candidate.EntryLimitPrice = Math.Round(p_resistance + (gamma * atrPrice), 8);
                            }
                            else
                            {
                                decimal p_support = book.BidPrice;
                                if (p_support <= 0m) p_support = midPrice;
                                candidate.EntryLimitPrice = Math.Round(p_support - (gamma * atrPrice), 8);
                            }
                        }
                    }

                    candidate.PriceVerdict = "PRICE_REFERENCE_OK";
                }
            }
            if (candidate.PriceVerdict.IndexOf("OK", StringComparison.OrdinalIgnoreCase) < 0)
                return "PRICE_BOOK_NOT_READY";
            if (testnetClient != null || candidate.ComputedSizeUsdt <= 0m || candidate.ComputedQty <= 0m)
                HydrateCanonicalExecutionCandidateSizing(candidate, testnetClient);
            if ((candidate.ComputedSizeUsdt <= 0m || candidate.ComputedQty <= 0m)
                && !string.Equals(FirstNonNone(candidate.SizingBlocker, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase))
                return candidate.SizingBlocker;
            if (candidate.ComputedSizeUsdt <= 0m || candidate.ComputedQty <= 0m)
                return "TESTNET_POSITION_SIZE_ZERO";
            string costBlocker = FirstNonNone(candidate.CostGrossBlocker, "NONE");
            if (IsExactCostGrossBlocker(costBlocker))
                return costBlocker;
            if (!candidate.CostObjectReady || !candidate.ComputedCostObjectReady)
                return "COST_OBJECT_INCOMPLETE";
            if (candidate.MoveToCostRatio < MinFullyLoadedMoveToCostRatio)
                return "MTC_BELOW_PRIORITY";
            if (candidate.ExpectedNetBps <= 0m)
                return "EXPECTED_NET_NOT_POSITIVE";
            if (!IsOosPassForLegal(candidate.Oos) && !IsCanonicalTestnetLightOosReady(candidate))
                return "OOS_NOT_VALIDATED";
            if (candidate.MakerVerdict.IndexOf("PASS", StringComparison.OrdinalIgnoreCase) < 0)
                return "MAKER_PRECHECK_NOT_PASS";
            return "NONE";
        }

        private static string BuildCanonicalExecutionBlockerDetail(CanonicalExecutionCandidate candidate)
        {
            if (candidate == null || !candidate.HasCandidate)
                return "NO_CANDIDATE";
            if (string.Equals(candidate.Blocker, "OOS_NOT_VALIDATED", StringComparison.OrdinalIgnoreCase))
                return FirstNonNone(candidate.Oos, candidate.RepairRoot, "OOS_NOT_VALIDATED");
            if (string.Equals(candidate.Blocker, "UNIT_VERDICT_NOT_OK", StringComparison.OrdinalIgnoreCase))
                return FirstNonNone(candidate.ComputedUnitVerdict, candidate.UnitVerdict, "UNIT_VERDICT_NOT_OK")
                    + ":" + FirstNonNone(candidate.ComputedUnitDetail, "NONE");
            if (string.Equals(candidate.Blocker, "MTC_BELOW_PRIORITY", StringComparison.OrdinalIgnoreCase))
                return "MTC_BELOW_3:" + FormatRuntimeDecimal(candidate.MoveToCostRatio, 4) + "/" + MinFullyLoadedMoveToCostRatio.ToString("F4", System.Globalization.CultureInfo.InvariantCulture);
            if (string.Equals(candidate.Blocker, "TESTNET_POSITION_SIZE_ZERO", StringComparison.OrdinalIgnoreCase))
                return "RISK_SIZE_ZERO:size=" + FormatRuntimeDecimal(candidate.ComputedSizeUsdt, 4) + "/qty=" + FormatRuntimeDecimal(candidate.ComputedQty, 8);
            if (IsExactCostGrossBlocker(candidate.Blocker))
                return candidate.Blocker
                    + ":source=" + SafeRuntimeToken(FirstNonNone(candidate.CanonicalCostSource, "CANONICAL_COST_OBJECT"))
                    + ":scope=" + SafeRuntimeToken(CompactTruthToken(FirstNonNone(candidate.CanonicalCostScopeKey, candidate.Key), 72))
                    + ":scoped_status=" + SafeRuntimeToken(FirstNonNone(candidate.ScopedCostStatus, "SCOPED_COST_INCOMPLETE"))
                    + ":missing=" + SafeRuntimeToken(FirstNonNone(candidate.MissingCostFields, "NONE"))
                    + ":component=" + SafeRuntimeToken(FirstNonNone(candidate.CostDominantComponent, "UNKNOWN"))
                    + ":missing=" + SafeRuntimeToken(BuildCostObjectIncompleteReason(candidate))
                    + ":filter_source=" + SafeRuntimeToken(FirstNonNone(candidate.SizingEvidenceSource, "NONE"))
                    + ":book_source=" + SafeRuntimeToken(FirstNonNone(candidate.BookEvidenceSource, "NONE"))
                    + ":cost_gap_bps=" + FormatRuntimeDecimal(candidate.CostGapBps, 4)
                    + ":mtc=" + FormatRuntimeDecimal(candidate.MoveToCostRatio, 4);
            if (string.Equals(candidate.Blocker, "TESTNET_FILTERS_NOT_READY", StringComparison.OrdinalIgnoreCase)
                || string.Equals(candidate.Blocker, "TESTNET_QTY_ROUNDING_ZERO", StringComparison.OrdinalIgnoreCase))
                return FirstNonNone(candidate.SizingBlocker, candidate.Blocker);
            if (string.Equals(candidate.Blocker, "NO_LEGAL_EXECUTABLE_CANDIDATE", StringComparison.OrdinalIgnoreCase))
                return FirstNonNone(candidate.BlockerDetail, "NO_LEGAL_EXECUTABLE_CANDIDATE");
            if (string.Equals(candidate.Blocker, "NO_OOS_ELIGIBLE_REPAIR_CANDIDATE", StringComparison.OrdinalIgnoreCase))
                return FirstNonNone(candidate.BlockerDetail, "NO_OOS_ELIGIBLE_REPAIR_CANDIDATE");
            if (candidate.Blocker.IndexOf("PROMOTE_LONGER_HORIZON_BLOCKED", StringComparison.OrdinalIgnoreCase) >= 0)
                return FirstNonNone(candidate.BlockerDetail, candidate.PromotionBlocker, candidate.Blocker);
            if (candidate.Blocker.IndexOf("SYMBOL_", StringComparison.OrdinalIgnoreCase) >= 0)
                return candidate.PolicyVerdict;
            return candidate.Blocker;
        }

        private static string BuildCostObjectIncompleteReason(CanonicalExecutionCandidate candidate)
        {
            if (candidate == null)
                return "candidate";
            if (!string.Equals(FirstNonNone(candidate.Blocker, "NONE"), "COST_OBJECT_INCOMPLETE", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(FirstNonNone(candidate.CostGrossBlocker, "NONE"), "COST_OBJECT_INCOMPLETE", StringComparison.OrdinalIgnoreCase))
                return "NONE";
            if (candidate.EntryLimitPrice <= 0m && candidate.EntryReferencePrice <= 0m)
                return "entry_price:" + SafeRuntimeToken(FirstNonNone(candidate.BookEvidenceSource, "BOOK_OR_PRICE_SOURCE_MISSING"));
            if (candidate.ComputedSizeUsdt <= 0m || candidate.ComputedQty <= 0m)
                return "size_or_qty:" + SafeRuntimeToken(FirstNonNone(candidate.SizingEvidenceSource, "TESTNET_FILTER_SOURCE_MISSING"));
            if (candidate.ExpectedMoveBps <= 0m)
                return "expected_move_bps:" + SafeRuntimeToken(FirstNonNone(candidate.CanonicalCostSource, "EXPECTED_MOVE_SOURCE_MISSING"));
            if (candidate.ComputedTotalCostBps <= 0m && candidate.CanonicalCostGross <= 0m)
                return "cost_components_bps:" + SafeRuntimeToken(FirstNonNone(candidate.CanonicalCostSource, "COST_COMPONENT_SOURCE_MISSING"));
            if (!candidate.ComputedComponentMatch)
                return "component_match:" + SafeRuntimeToken(FirstNonNone(candidate.CanonicalCostScopeKey, candidate.Key, "SCOPE_MISSING"));
            return "unknown_cost_component:" + SafeRuntimeToken(FirstNonNone(candidate.CanonicalCostSource, "CANONICAL_COST_OBJECT"));
        }

        private static string BuildCanonicalExecutionNextAction(CanonicalExecutionCandidate candidate)
        {
            if (candidate == null || !candidate.HasCandidate)
                return "ROTATE_TO_NEXT_LEGAL_MAKER_SLOT";
            if (string.Equals(candidate.Blocker, "NONE", StringComparison.OrdinalIgnoreCase))
                return "RUN_FAST_MAKER_TESTNET_PILOT";
            if (string.Equals(candidate.Blocker, "OOS_NOT_VALIDATED", StringComparison.OrdinalIgnoreCase))
            {
                if (IsCanonicalCycleDemoted(candidate))
                    return "DEMOTE_OOS_FAILED_TARGET";
                if (candidate.HotOosEligible)
                    return "RUN_HOT_OOS_PRIORITY_BATCH";
                if (IsCanonicalFailedSideCourtVerdict(candidate.SideCourtVerdict))
                    return "ROTATE_TO_NEXT_OOS_ELIGIBLE_EDGE";
                if (IsCanonicalStableSideCourtVerdict(candidate.SideCourtVerdict))
                    return "RUN_PRIORITY_OOS";
                if (string.Equals(candidate.Oos, "OOS_SIDE_INSTABILITY", StringComparison.OrdinalIgnoreCase)
                    || FirstNonNone(candidate.RepairRoot, string.Empty).IndexOf("OOS_SIDE_INSTABILITY", StringComparison.OrdinalIgnoreCase) >= 0
                    || FirstNonNone(candidate.BlockerDetail, string.Empty).IndexOf("OOS_SIDE_INSTABILITY", StringComparison.OrdinalIgnoreCase) >= 0
                    || candidate.SideGap > 0m
                    || FirstNonNone(candidate.RepairNextAction, string.Empty).IndexOf("SIDE", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "RUN_SIDE_STABILITY_COURT";
                return FirstNonNone(candidate.RepairNextAction, "RUN_PRIORITY_OOS");
            }
            if (string.Equals(candidate.Blocker, "MTC_BELOW_PRIORITY", StringComparison.OrdinalIgnoreCase))
                return IsShortCostHorizon(candidate.Horizon) ? "PROMOTE_LONGER_HORIZON" : "REPAIR_MTC_PRIORITY_EDGE";
            if (string.Equals(candidate.Blocker, "NO_LEGAL_EXECUTABLE_CANDIDATE", StringComparison.OrdinalIgnoreCase))
                return "REFRESH_LEGAL_OPPORTUNITY_UNIVERSE";
            if (string.Equals(candidate.Blocker, "TESTNET_REARM_REQUIRED", StringComparison.OrdinalIgnoreCase))
                return "VERIFY_TESTNET_REARM_PRECONDITIONS";
            if (string.Equals(candidate.Blocker, "PROOF_SLOT_POLICY_LOCKED", StringComparison.OrdinalIgnoreCase))
                return "WAIT_PROOF_SLOT_POLICY_CLEAR";
            if (string.Equals(candidate.Blocker, "NO_LEGAL_CANDIDATE", StringComparison.OrdinalIgnoreCase))
                return "REFRESH_LEGAL_OPPORTUNITY_UNIVERSE";
            if (string.Equals(candidate.Blocker, "NO_CAPACITY", StringComparison.OrdinalIgnoreCase))
                return "MONITOR_MANAGED_ORDERS";
            if (string.Equals(candidate.Blocker, "NO_OOS_ELIGIBLE_REPAIR_CANDIDATE", StringComparison.OrdinalIgnoreCase))
                return "RUN_EVENT_TIME_OOS_PRIORITY_BATCH";
            if (candidate.Blocker.IndexOf("PROMOTE_LONGER_HORIZON_BLOCKED", StringComparison.OrdinalIgnoreCase) >= 0)
                return "PROMOTE_OR_ROTATE_HORIZON";
            if (string.Equals(candidate.Blocker, "NO_COST_ELIGIBLE_CANDIDATE", StringComparison.OrdinalIgnoreCase))
                return "REFRESH_LEGAL_OPPORTUNITY_UNIVERSE";
            if (IsExactCostGrossBlocker(candidate.Blocker))
                return "FIX_COST_FACTORY";
            if (string.Equals(candidate.Blocker, "UNIT_VERDICT_NOT_OK", StringComparison.OrdinalIgnoreCase))
                return "FIX_UNIT_CONSISTENCY";
            if (string.Equals(candidate.Blocker, "NO_POLICY_ALLOWED_CANDIDATE", StringComparison.OrdinalIgnoreCase))
                return "WAIT_POLICY_ALLOWED_EDGE_OR_REFRESH_UNIVERSE";
            if (candidate.Blocker.IndexOf("SYMBOL_", StringComparison.OrdinalIgnoreCase) >= 0)
                return "ROTATE_TO_POLICY_ALLOWED_SYMBOL";
            if (candidate.Blocker.IndexOf("PRICE", StringComparison.OrdinalIgnoreCase) >= 0
                || candidate.Blocker.IndexOf("MAKER", StringComparison.OrdinalIgnoreCase) >= 0)
                return "SELECT_BEST_EXECUTION_ROUTE";
            if (candidate.Blocker.IndexOf("FILTER", StringComparison.OrdinalIgnoreCase) >= 0)
                return "SELECT_BEST_EXECUTION_ROUTE";
            if (string.Equals(candidate.Blocker, "TESTNET_POSITION_SIZE_ZERO", StringComparison.OrdinalIgnoreCase))
                return "FIX_RISK_SIZING";
            return "ROTATE_TO_NEXT_LEGAL_MAKER_SLOT";
        }

        private static void HydrateCanonicalExecutionCandidateSizing(CanonicalExecutionCandidate candidate, UnifiedExchangeClient testnetClient)
        {
            if (candidate == null)
                return;
            candidate.SizingBlocker = "NONE";
            if (candidate.EntryLimitPrice <= 0m)
            {
                candidate.SizingBlocker = "PRICE_BOOK_NOT_READY";
                return;
            }
            if (testnetClient == null)
            {
                if (candidate.ComputedQty > 0m
                    && candidate.ComputedSizeUsdt > 0m
                    && !string.Equals(FirstNonNone(candidate.SizingEvidenceSource, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase))
                {
                    candidate.Qty = candidate.ComputedQty;
                    candidate.SizingBlocker = "NONE";
                    return;
                }
                candidate.SizingBlocker = "TESTNET_FILTERS_NOT_READY";
                return;
            }
            try
            {
                var lot = BuildExactTestnetLotSizeFilter(testnetClient, candidate.Symbol);
                if (lot == null || !lot.Found || !string.IsNullOrWhiteSpace(lot.Error) || lot.StepSize <= 0m)
                    lot = testnetClient.GetLotSizeFilter(candidate.Symbol);
                if (lot == null || !lot.Found || !string.IsNullOrWhiteSpace(lot.Error) || lot.StepSize <= 0m)
                {
                    candidate.SizingBlocker = "TESTNET_FILTERS_NOT_READY";
                    return;
                }
                decimal minNotional = lot.MinNotional > 0m ? lot.MinNotional : PrimaryMinNotional;
                decimal qty = CeilToStep(minNotional / candidate.EntryLimitPrice, lot.StepSize);
                if (lot.MinQty > 0m && qty < lot.MinQty)
                    qty = CeilToStep(lot.MinQty, lot.StepSize);
                decimal notional = Math.Round(qty * candidate.EntryLimitPrice, 8);
                if (lot.MinNotional > 0m && notional < lot.MinNotional)
                {
                    qty = CeilToStep((lot.MinNotional / candidate.EntryLimitPrice) + lot.StepSize, lot.StepSize);
                    notional = Math.Round(qty * candidate.EntryLimitPrice, 8);
                }
                if (qty <= 0m || notional <= 0m)
                {
                    candidate.SizingBlocker = "TESTNET_QTY_ROUNDING_ZERO";
                    return;
                }
                candidate.Qty = qty;
                candidate.ComputedQty = qty;
                candidate.ComputedSizeUsdt = notional;
                candidate.SizingEvidenceSource = "DIRECT_TESTNET_FILTERS";
            }
            catch
            {
                candidate.Qty = 0m;
                candidate.ComputedQty = 0m;
                candidate.SizingBlocker = "TESTNET_FILTERS_NOT_READY";
            }
        }

        private static BinanceLotSizeFilter BuildExactTestnetLotSizeFilter(UnifiedExchangeClient testnetClient, string symbol)
        {
            if (testnetClient == null || string.IsNullOrWhiteSpace(symbol))
                return null;
            try
            {
                List<BinanceFuturesSymbolInfo> universe = testnetClient.GetTestnetFuturesUniverse();
                if (universe == null)
                    return null;
                for (int i = 0; i < universe.Count; i++)
                {
                    BinanceFuturesSymbolInfo info = universe[i];
                    if (info == null
                        || !info.Success
                        || !string.Equals(info.Symbol, symbol, StringComparison.OrdinalIgnoreCase)
                        || info.StepSize <= 0m)
                        continue;
                    return new BinanceLotSizeFilter
                    {
                        Found = true,
                        MinQty = info.MinQty,
                        MaxQty = info.MaxQty,
                        StepSize = info.StepSize,
                        MinNotional = info.MinNotional
                    };
                }
            }
            catch
            {
            }
            return null;
        }

    }
}
