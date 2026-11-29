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
    /// The ApplyCanonicalExecutionCandidateTruth module: 16 members, 831 lines, 2 entry point(s).
    ///
    /// Gathered here 2026-08-19 from 4 partials. It was a module the whole time -- the largest set of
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
        // gathered from AccountReconciliation
        // ------------------------------------------------------------------------------------------------

        private static bool IsAutoRearmGreenValidationFresh()
        {
            try
            {
                // Mode-scoped 2026-07-24: RuntimeProofsRoot now carries a mode segment (mirrors
                // RuntimeLiveRoot); this bypassed CanonicalPaths with a hardcoded flat path, which would
                // silently stop finding the file once proofs moved under runtime/proofs/<mode>/.
                string mode = Apex.Platform.RootResolution.ActiveModeResolver.Resolve(null);
                string path = System.IO.Path.Combine(@"C:\APEX\runtime\proofs", mode, "validation_freshness_contract.json");
                if (!System.IO.File.Exists(path))
                    return false;
                string raw = System.IO.File.ReadAllText(path);
                return IsJsonBoolTrue(raw, "IsFresh")
                    && IsJsonBoolTrue(raw, "AllPassed")
                    && raw.IndexOf("VALIDATION_FRESHNESS_FULLY_MAXED", StringComparison.OrdinalIgnoreCase) >= 0;
            }
            catch
            {
                return false;
            }
        }

        private static bool IsDominantCanonicalFinalBlocker(string blocker)
        {
            string safe = FirstNonNone(blocker, "NONE");
            if (string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase))
                return false;
            if (IsPreciseProofSlotBlocker(safe))
                return true;
            return string.Equals(safe, "RUNTIME_POLICY_SYMBOL_SUPPRESSED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "NO_POLICY_ALLOWED_CANDIDATE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "SYMBOL_FORBIDDEN", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "SYMBOL_SUPPRESSED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "SYMBOL_HOLD_WATCH_ONLY", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "SYMBOL_KILLED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "SYMBOL_INVALID", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "NO_LEGAL_EXECUTABLE_CANDIDATE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "NO_OOS_ELIGIBLE_REPAIR_CANDIDATE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "NO_COST_ELIGIBLE_CANDIDATE", StringComparison.OrdinalIgnoreCase)
                || safe.IndexOf("PROMOTE_LONGER_HORIZON_BLOCKED", StringComparison.OrdinalIgnoreCase) >= 0
                || string.Equals(safe, "OOS_NOT_VALIDATED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "UNIT_VERDICT_NOT_OK", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "PRICE_BOOK_NOT_READY", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "TESTNET_FILTERS_NOT_READY", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "TESTNET_POSITION_SIZE_ZERO", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "MTC_BELOW_PRIORITY", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "EXPECTED_NET_NOT_POSITIVE", StringComparison.OrdinalIgnoreCase)
                || IsExactMakerPrecheckBlocker(safe)
                || IsExactCostGrossBlocker(safe);
        }

        private static bool IsJsonBoolTrue(string raw, string key)
        {
            if (string.IsNullOrWhiteSpace(raw) || string.IsNullOrWhiteSpace(key))
                return false;

            string needle = "\"" + key + "\"";
            int keyIndex = raw.IndexOf(needle, StringComparison.OrdinalIgnoreCase);
            if (keyIndex < 0)
                return false;

            int colonIndex = raw.IndexOf(':', keyIndex + needle.Length);
            if (colonIndex < 0)
                return false;

            int valueIndex = colonIndex + 1;
            while (valueIndex < raw.Length && char.IsWhiteSpace(raw[valueIndex]))
                valueIndex++;

            return valueIndex + 4 <= raw.Length
                && string.Compare(raw, valueIndex, "true", 0, 4, StringComparison.OrdinalIgnoreCase) == 0;
        }

        private static bool IsPolicyOrRuntimeFinalBlocker(string blocker)
        {
            string safe = FirstNonNone(blocker, "NONE");
            return string.Equals(safe, "RUNTIME_POLICY_SYMBOL_SUPPRESSED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "NO_POLICY_ALLOWED_CANDIDATE", StringComparison.OrdinalIgnoreCase)
                || safe.IndexOf("SYMBOL_", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool IsTransientPrecheckOrCostBlocker(string blocker)
        {
            string safe = FirstNonNone(blocker, "NONE");
            return IsExactMakerPrecheckBlocker(safe)
                || IsExactCostGrossBlocker(safe)
                || string.Equals(safe, "EXPECTED_NET_NOT_POSITIVE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "MTC_BELOW_PRIORITY", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "NO_LEGAL_EXECUTABLE_CANDIDATE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "NO_COST_ELIGIBLE_CANDIDATE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "NO_OOS_ELIGIBLE_REPAIR_CANDIDATE", StringComparison.OrdinalIgnoreCase);
        }

        // ------------------------------------------------------------------------------------------------
        // gathered from AutoRearm
        // ------------------------------------------------------------------------------------------------

        private static string BuildAutoRearmTradeGateBlocker(CanonicalExecutionCandidate candidate)
        {
            if (candidate == null || !candidate.HasCandidate)
                return "NO_LEGAL_CANDIDATE";
            if (!IsPolicyAllowedCanonicalCandidate(candidate))
                return BuildCanonicalExecutionCandidateBlocker(candidate, null);
            if (!string.Equals(candidate.Side, "LONG", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(candidate.Side, "SHORT", StringComparison.OrdinalIgnoreCase))
                return "SIDE_NO_TRADE";
            if (string.Equals(FirstNonNone(candidate.Horizon, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase))
                return "HORIZON_MISSING";
            if (!string.Equals(FirstNonNone(candidate.PromotionBlocker, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase))
                return candidate.PromotionBlocker;
            string unit = FirstNonNone(candidate.ComputedUnitVerdict, candidate.UnitVerdict, "UNKNOWN");
            if (!string.Equals(unit, "OK", StringComparison.OrdinalIgnoreCase))
                return "UNIT_VERDICT_NOT_OK";
            if (!(candidate.BookReady || candidate.Bid > 0m || candidate.Ask > 0m))
                return "PRICE_BOOK_NOT_READY";
            if (candidate.ComputedSizeUsdt <= 0m || candidate.ComputedQty <= 0m)
                return "TESTNET_POSITION_SIZE_ZERO";
            string missingCostFields = FirstNonNone(candidate.MissingCostFields, "NONE");
            string scopedCostStatus = FirstNonNone(candidate.ScopedCostStatus, "NONE");
            if (!string.Equals(missingCostFields, "NONE", StringComparison.OrdinalIgnoreCase)
                || scopedCostStatus.IndexOf("INCOMPLETE", StringComparison.OrdinalIgnoreCase) >= 0)
                return "COST_OBJECT_INCOMPLETE";
            string costBlocker = FirstNonNone(candidate.CostGrossBlocker, "NONE");
            if (IsExactCostGrossBlocker(costBlocker))
                return costBlocker;
            string candidateBlocker = FirstNonNone(candidate.Blocker, "NONE");
            if (IsExactCostGrossBlocker(candidateBlocker))
                return candidateBlocker;
            if (candidate.MoveToCostRatio < MinFullyLoadedMoveToCostRatio)
                return "MTC_BELOW_PRIORITY";
            if (candidate.ExpectedNetBps <= 0m)
                return "EXPECTED_NET_NOT_POSITIVE";
            if (!(IsOosPassForLegal(candidate.Oos) || IsCanonicalTestnetLightOosReady(candidate)))
                return BuildCanonicalTestnetLightOosBlocker(candidate);
            string maker = FirstNonNone(candidate.MakerVerdict, "UNKNOWN");
            if (maker.IndexOf("PASS", StringComparison.OrdinalIgnoreCase) < 0)
                return FirstNonNone(candidate.MakerVerdict, "MAKER_PRECHECK_NOT_PASS");
            return "NONE";
        }

        private static void HydrateAutoRearmRaceFromCurrentBoards(ExecutionSessionState session, CanonicalExecutionCandidate candidate)
        {
            if (session == null || candidate == null || !candidate.HasCandidate)
                return;
            string truth = SafeText(session.DecisionCardTruth, string.Empty)
                + "|" + SafeText(session.AdaptiveHorizonBoard, string.Empty)
                + "|" + SafeText(session.OosPassMtcProximityBoard, string.Empty)
                + "|" + SafeText(session.EvRankingBoard, string.Empty)
                + "|" + SafeText(session.SurvivorProductReadbackBundle, string.Empty);
            string race = FirstNonNone(
                ExtractDelimitedValue(truth, "legal_candidate_race"),
                ExtractDecisionTruthValue(truth, "legal_candidate_race"),
                "UNKNOWN");
            if (!string.Equals(race, "LEGAL_CANDIDATE_FOUND", StringComparison.OrdinalIgnoreCase))
                return;
            candidate.LegalCandidateRace = "LEGAL_CANDIDATE_FOUND";
            int executableCount = ParseInt(FirstNonNone(
                ExtractDelimitedValue(truth, "legal_executable_candidates"),
                ExtractDecisionTruthValue(truth, "legal_executable_candidates"),
                "1"), 1);
            candidate.LegalExecutableCandidateCount = Math.Max(candidate.LegalExecutableCandidateCount, Math.Max(1, executableCount));
            string promotionBlocker = FirstNonNone(
                ExtractDelimitedValue(truth, "promotion_blocker"),
                ExtractDelimitedValue(truth, "canonical_promotion_blocker"),
                ExtractDecisionTruthValue(truth, "promotion_blocker"),
                "NONE");
            if (string.Equals(FirstNonNone(candidate.PromotionBlocker, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(promotionBlocker, "NONE", StringComparison.OrdinalIgnoreCase))
                candidate.PromotionBlocker = FirstNonNone(promotionBlocker, "NONE");
            string costBlocker = FirstNonNone(
                ExtractDelimitedValue(truth, "cost_blocker"),
                ExtractDecisionTruthValue(truth, "cost_blocker"),
                "NONE");
            if (string.Equals(costBlocker, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(FirstNonNone(candidate.CostGrossBlocker, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase))
                candidate.CostGrossBlocker = costBlocker;
            decimal mtc = ParseDecimal(FirstNonNone(
                ExtractDelimitedValue(truth, "mtc"),
                ExtractDelimitedValue(truth, "move_to_cost_ratio"),
                ExtractDecisionTruthValue(truth, "mtc"),
                "0"), 0m);
            if (candidate.MoveToCostRatio <= 0m && mtc > 0m)
                candidate.MoveToCostRatio = mtc;
            decimal net = ParseDecimal(FirstNonNone(
                ExtractDelimitedValue(truth, "expected_net_bps"),
                ExtractDelimitedValue(truth, "fully_loaded_net"),
                ExtractDecisionTruthValue(truth, "expected_net_bps"),
                "0"), 0m);
            if (candidate.ExpectedNetBps <= 0m && net > 0m)
                candidate.ExpectedNetBps = net;
            string selectedHorizon = FirstNonNone(
                ExtractDelimitedValue(truth, "selected_legal_horizon"),
                ExtractDelimitedValue(truth, "selected_horizon"),
                ExtractDecisionTruthValue(truth, "selected_legal_horizon"),
                "NONE");
            if (!string.Equals(selectedHorizon, "NONE", StringComparison.OrdinalIgnoreCase))
                candidate.SelectedLegalHorizon = selectedHorizon;
        }

        private static bool IsAutoRearmIncidentFree()
        {
            try
            {
                string combined = Apex.Platform.RootResolution.ActiveModeResolver.ResolveRuntimeLiveRoot();
                string path = System.IO.Path.Combine(combined, "SYSTEM_INCIDENTS.json");
                if (!System.IO.File.Exists(path))
                    return true;
                string raw = System.IO.File.ReadAllText(path);
                if (raw.IndexOf("\"count\":0", StringComparison.OrdinalIgnoreCase) >= 0
                    || raw.IndexOf("\"Count\":0", StringComparison.OrdinalIgnoreCase) >= 0
                    || raw.IndexOf("\"incident_count\":0", StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
                return raw.IndexOf("\"incidents\":[]", StringComparison.OrdinalIgnoreCase) >= 0
                    || raw.IndexOf("\"Incidents\":[]", StringComparison.OrdinalIgnoreCase) >= 0;
            }
            catch
            {
                return false;
            }
        }

        private static bool IsCanonicalTradeGateExecutableForAutoRearm(CanonicalExecutionCandidate candidate)
        {
            if (candidate == null || !candidate.HasCandidate)
                return false;
            if (!IsPolicyAllowedCanonicalCandidate(candidate))
                return false;
            if (candidate.IsExecutable
                && string.Equals(FirstNonNone(candidate.Blocker, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase)
                && string.Equals(FirstNonNone(candidate.PromotionBlocker, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase))
                return true;
            bool legalRaceFound = string.Equals(FirstNonNone(candidate.LegalCandidateRace, "UNKNOWN"), "LEGAL_CANDIDATE_FOUND", StringComparison.OrdinalIgnoreCase);
            if (candidate.LegalExecutableCandidateCount <= 0 && !legalRaceFound)
                return false;
            string costBlocker = FirstNonNone(candidate.CostGrossBlocker, "NONE");
            string unit = FirstNonNone(candidate.ComputedUnitVerdict, candidate.UnitVerdict, "UNKNOWN");
            string maker = FirstNonNone(candidate.MakerVerdict, "UNKNOWN");
            return string.Equals(FirstNonNone(candidate.PromotionBlocker, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase)
                && IsPolicyAllowedCanonicalCandidate(candidate)
                && (IsOosPassForLegal(candidate.Oos) || IsCanonicalTestnetLightOosReady(candidate))
                && string.Equals(unit, "OK", StringComparison.OrdinalIgnoreCase)
                && (candidate.BookReady || candidate.Bid > 0m || candidate.Ask > 0m)
                && candidate.ComputedSizeUsdt > 0m
                && candidate.ComputedQty > 0m
                && !IsExactCostGrossBlocker(costBlocker)
                && candidate.MoveToCostRatio >= MinFullyLoadedMoveToCostRatio
                && candidate.ExpectedNetBps > 0m
                && maker.IndexOf("PASS", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool IsFlatAndUnresolvedProofFreeForAutoRearm(ExecutionSessionState session)
        {
            if (session == null)
                return false;
            return session.ActiveProofCount <= 0
                && session.ExchangeOpenOrderCount <= 0
                && session.ExchangeOpenPositionCount <= 0
                && session.OpenProofOrderCount <= 0
                && session.TradeProofOpenOrderId <= 0L
                && session.TradeProofCloseOrderId <= 0L
                && session.EntryOrderId <= 0L
                && session.BuyOrderId <= 0L
                && session.SellOrderId <= 0L
                && session.ActiveExitOrderId <= 0L
                && session.StaleExitOrderId <= 0L;
        }

        private static bool IsLawfulAutoTestnetRearmAllowed(
            ExecutionSessionState session,
            CanonicalExecutionCandidate candidate,
            out string blocker,
            out string slotStatus,
            out string capacityReason)
        {
            blocker = "NONE";
            slotStatus = "AUTO_TESTNET_REARM_ALLOWED";
            capacityReason = "FLAT_VALIDATED_SLOT_READY";
            if (!IsCanonicalTradeGateExecutableForAutoRearm(candidate))
            {
                blocker = "NO_LEGAL_CANDIDATE";
                slotStatus = "NO_LEGAL_CANDIDATE";
                capacityReason = "CANONICAL_CANDIDATE_NOT_EXECUTABLE";
                return false;
            }
            if (!string.Equals(FirstNonNone(candidate.Route, "USDT_MAKER"), "USDT_MAKER", StringComparison.OrdinalIgnoreCase))
            {
                blocker = "PROOF_SLOT_POLICY_LOCKED";
                slotStatus = "AUTO_REARM_BLOCKED_ROUTE";
                capacityReason = "ROUTE_NOT_USDT_MAKER";
                return false;
            }
            if (!IsFlatAndUnresolvedProofFreeForAutoRearm(session))
            {
                blocker = "PROOF_SLOT_POLICY_LOCKED";
                slotStatus = "AUTO_REARM_BLOCKED_EXPOSURE";
                capacityReason = "DIRECT_TESTNET_NOT_FLAT_OR_UNRESOLVED_PROOF";
                return false;
            }
            if (!IsMainnetLockedForAutoRearm(session))
            {
                blocker = "PROOF_SLOT_POLICY_LOCKED";
                slotStatus = "AUTO_REARM_BLOCKED_MAINNET";
                capacityReason = "MAINNET_NOT_LOCKED_NO_PROOF";
                return false;
            }
            if (!IsAutoRearmIncidentFree())
            {
                blocker = "PROOF_SLOT_POLICY_LOCKED";
                slotStatus = "AUTO_REARM_BLOCKED_INCIDENTS";
                capacityReason = "INCIDENTS_NOT_ZERO";
                return false;
            }
            if (!IsAutoRearmGreenValidationFresh())
            {
                blocker = "VALIDATION_NOT_FRESH";
                slotStatus = "AUTO_REARM_BLOCKED_VALIDATION";
                capacityReason = "VALIDATION_FRESHNESS_CONTRACT_NOT_FRESH_GREEN";
                return false;
            }
            int remaining = session == null ? 0 : session.ParallelProofCapacityRemaining;
            if (remaining <= 0 && session != null)
                remaining = Math.Max(0, ImmediateParallelMakerSlots - Math.Max(0, CountCsvTokens(session.ActiveProofEdges)));
            if (remaining <= 0)
            {
                blocker = "NO_CAPACITY";
                slotStatus = "AUTO_REARM_BLOCKED_CAPACITY";
                capacityReason = "PARALLEL_PROOF_CAPACITY_ZERO";
                return false;
            }
            return true;
        }

        private static bool IsMainnetLockedForAutoRearm(ExecutionSessionState session)
        {
            string readback = SafeText(session == null ? null : session.SurvivorProductReadbackBundle, string.Empty);
            string mainnet = FirstNonNone(
                ExtractDelimitedValue(readback, ReadbackKeys.MainnetState),
                ExtractDelimitedValue(readback, ReadbackKeys.Mainnet),
                "LOCKED_NO_PROOF");
            return string.Equals(mainnet, "LOCKED_NO_PROOF", StringComparison.OrdinalIgnoreCase)
                || string.Equals(mainnet, "LOCKED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(mainnet, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(mainnet, "WAIT_ARM", StringComparison.OrdinalIgnoreCase)
                || string.Equals(mainnet, "FORBIDDEN", StringComparison.OrdinalIgnoreCase);
        }

        // ------------------------------------------------------------------------------------------------
        // gathered from CanonicalExecutionTruth
        // ------------------------------------------------------------------------------------------------

        private static void ApplyCanonicalExecutionCandidateTruth(ExecutionSessionState session, UnifiedExchangeClient testnetClient, BinanceMainnetReadOnlyClient mainnetReadOnlyClient)
        {
            if (session == null)
                return;
            bool isSessionActiveOrPending = string.Equals(session.SessionStatus, "ENTRY_PENDING", StringComparison.OrdinalIgnoreCase)
                || string.Equals(session.SessionStatus, "POSITION_ACTIVE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(session.SessionStatus, "EXIT_PENDING", StringComparison.OrdinalIgnoreCase);
            if (isSessionActiveOrPending)
                return;
            CanonicalExecutionCandidate candidate = ResolveCanonicalExecutionCandidateRuntime.ResolveCanonicalExecutionCandidate(session, testnetClient, mainnetReadOnlyClient);
            if (candidate == null || !candidate.HasCandidate)
                return;
            if (candidate.Bid > 0m && candidate.Ask > 0m && candidate.EntryLimitPrice > 0m)
            {
                session.BookBidPrice = candidate.Bid;
                session.BookAskPrice = candidate.Ask;
                session.EntryReferencePrice = candidate.EntryReferencePrice;
                session.EntryLimitPrice = candidate.EntryLimitPrice;
                session.SignalPrice = candidate.EntryLimitPrice;
                session.FinalGatePrice = candidate.EntryLimitPrice;
                session.SpreadSnapshotBps = candidate.Bid > 0m ? Math.Round((candidate.Ask - candidate.Bid) / candidate.Bid * 10000m, 4) : session.SpreadSnapshotBps;
            }
            string finalBlocker = ResolveCanonicalFinalBlocker(session, candidate);
            string finalNextAction = string.Equals(finalBlocker, "NONE", StringComparison.OrdinalIgnoreCase)
                ? "RUN_FAST_MAKER_TESTNET_PILOT"
                : BuildCanonicalDecisionCardBlockerNextAction(finalBlocker, candidate.Horizon);
            if (!string.Equals(finalBlocker, "NONE", StringComparison.OrdinalIgnoreCase)
                && string.Equals(finalBlocker, FirstNonNone(candidate.Blocker, "NONE"), StringComparison.OrdinalIgnoreCase)
                && !string.Equals(FirstNonNone(candidate.NextAction, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase))
                finalNextAction = candidate.NextAction;
            finalNextAction = BuildCanonicalAuthoritativeNextAction(finalBlocker, finalNextAction, candidate.Horizon);
            string originalBlocker = FirstNonNone(candidate.Blocker, "NONE");
            bool finalExecutable = candidate.IsExecutable
                && string.Equals(finalBlocker, "NONE", StringComparison.OrdinalIgnoreCase)
                && string.Equals(FirstNonNone(candidate.PromotionBlocker, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase);
            candidate.AutoRearmStatus = "AUTO_REARM_NOT_EVALUATED";
            candidate.AutoRearmBlocker = "NONE";
            candidate.ProofSlotStatus = "PROOF_SLOT_NOT_EVALUATED";
            candidate.ProofSlotCapacityReason = "NOT_EVALUATED";
            candidate.ExecutableAfterAutoRearm = false;
            HydrateAutoRearmRaceFromCurrentBoards(session, candidate);
            bool candidateLegallyExecutable = IsCanonicalTradeGateExecutableForAutoRearm(candidate);
            string autoRearmGateBlocker = candidateLegallyExecutable ? "NONE" : BuildAutoRearmTradeGateBlocker(candidate);
            if (candidateLegallyExecutable
                && (string.Equals(finalBlocker, "NONE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(finalBlocker, "NO_LEGAL_TESTNET_PROOF_SLOT", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(finalBlocker, "TESTNET_REARM_REQUIRED", StringComparison.OrdinalIgnoreCase)))
            {
                string autoBlocker;
                string slotStatus;
                string capacityReason;
                bool autoRearmAllowed = IsLawfulAutoTestnetRearmAllowed(session, candidate, out autoBlocker, out slotStatus, out capacityReason);
                candidate.AutoRearmStatus = autoRearmAllowed ? "AUTO_TESTNET_REARM_ALLOWED" : "AUTO_TESTNET_REARM_BLOCKED";
                candidate.AutoRearmBlocker = autoBlocker;
                candidate.ProofSlotStatus = slotStatus;
                candidate.ProofSlotCapacityReason = capacityReason;
                candidate.ExecutableAfterAutoRearm = autoRearmAllowed;
                finalBlocker = autoRearmAllowed ? "NONE" : autoBlocker;
                finalNextAction = autoRearmAllowed ? "RUN_FAST_MAKER_TESTNET_PILOT" : BuildCanonicalDecisionCardBlockerNextAction(finalBlocker, candidate.Horizon);
                finalNextAction = BuildCanonicalAuthoritativeNextAction(finalBlocker, finalNextAction, candidate.Horizon);
                finalExecutable = autoRearmAllowed;
            }
            else if (candidate.HasCandidate
                && !candidateLegallyExecutable
                && (string.Equals(finalBlocker, "NO_LEGAL_TESTNET_PROOF_SLOT", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(finalBlocker, "TESTNET_REARM_REQUIRED", StringComparison.OrdinalIgnoreCase)))
            {
                finalBlocker = FirstNonNone(autoRearmGateBlocker, "NO_LEGAL_CANDIDATE");
                finalNextAction = BuildCanonicalDecisionCardBlockerNextAction(finalBlocker, candidate.Horizon);
                finalNextAction = BuildCanonicalAuthoritativeNextAction(finalBlocker, finalNextAction, candidate.Horizon);
                candidate.AutoRearmStatus = "AUTO_TESTNET_REARM_NOT_REACHED";
                candidate.AutoRearmBlocker = finalBlocker;
                candidate.ProofSlotStatus = "PROOF_SLOT_NOT_EVALUATED_EARLIER_GATE";
                candidate.ProofSlotCapacityReason = "TRADE_GATE_NOT_EXECUTABLE";
            }
            else if (candidate.HasCandidate && string.Equals(finalBlocker, "NO_LEGAL_TESTNET_PROOF_SLOT", StringComparison.OrdinalIgnoreCase))
            {
                finalBlocker = candidateLegallyExecutable ? "NO_LEGAL_TESTNET_PROOF_SLOT" : "NO_LEGAL_CANDIDATE";
                finalNextAction = BuildCanonicalDecisionCardBlockerNextAction(finalBlocker, candidate.Horizon);
                finalNextAction = BuildCanonicalAuthoritativeNextAction(finalBlocker, finalNextAction, candidate.Horizon);
                candidate.AutoRearmStatus = "AUTO_TESTNET_REARM_BLOCKED";
                candidate.AutoRearmBlocker = finalBlocker;
                candidate.ProofSlotStatus = "PROOF_SLOT_NOT_AVAILABLE";
                candidate.ProofSlotCapacityReason = "GENERIC_SLOT_BLOCKER_REPLACED";
            }
            if (!finalExecutable)
            {
                candidate.IsExecutable = false;
                candidate.Blocker = finalBlocker;
                candidate.NextAction = finalNextAction;
                candidate.Mode = "REPAIR_TARGET";
                if (string.Equals(FirstNonNone(candidate.BlockerDetail, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase)
                    || !string.Equals(originalBlocker, finalBlocker, StringComparison.OrdinalIgnoreCase))
                    candidate.BlockerDetail = finalBlocker;
            }
            bool readyBlockedByRearm = !finalExecutable
                && candidateLegallyExecutable
                && (string.Equals(finalBlocker, "TESTNET_REARM_REQUIRED", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(finalBlocker, "PROOF_SLOT_POLICY_LOCKED", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(finalBlocker, "NO_CAPACITY", StringComparison.OrdinalIgnoreCase));
            string state = finalExecutable ? "EXECUTABLE_TESTNET_MAKER_READY" : (readyBlockedByRearm ? "READY_BLOCKED_BY_TESTNET_REARM" : "SCAN_ONLY");
            string blocker = finalExecutable ? "NONE" : finalBlocker;
            decimal cardQty = finalExecutable ? candidate.Qty : 0m;
            string canonicalFilterStatus = BuildCanonicalFilterStatus(candidate);
            string canonicalBookStatus = BuildCanonicalBookStatus(candidate);
            string promotionOosAction = BuildCanonicalPromotionDetailValue(candidate, "oos_action");
            string promotionDemotionOrRescue = BuildCanonicalPromotionDetailValue(candidate, "demotion_or_rescue");
            session.DecisionCardTruth = BuildDecisionCardTruthLine(session, candidate.Symbol, candidate.Side, candidate.Horizon, cardQty, 1, state, blocker);
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "canonical_execution_candidate", candidate.Key);
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "canonical_execution_mode", candidate.Mode);
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "canonical_execution_score", FormatRuntimeDecimal(candidate.LegalProfitScore, 4));
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "canonical_repair_score", FormatRuntimeDecimal(candidate.RepairScore, 4));
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "canonical_execution_blocker", blocker);
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "canonical_execution_blocker_detail", candidate.BlockerDetail);
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "canonical_execution_next_action", finalNextAction);
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "promotion_oos_action", promotionOosAction);
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "promotion_demotion_or_rescue", promotionDemotionOrRescue);
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "canonical_repair_next_action", candidate.RepairNextAction);
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "side_court_verdict", candidate.SideCourtVerdict);
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "side_court_demoted", candidate.SideCourtDemoted.ToString().ToLowerInvariant());
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "side_court_demote_reason", FirstNonNone(candidate.SideCourtDemotionReason, "NONE"));
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "hot_oos", candidate.HotOosEligible.ToString().ToLowerInvariant());
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "hot_oos_verdict", FirstNonNone(candidate.HotOosVerdict, "NONE"));
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "testnet_oos_lane", candidate.TestnetLightOosEligible ? "LIGHT_ALLOWED" : "FULL_OOS_REQUIRED");
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "testnet_oos_verdict", FirstNonNone(candidate.TestnetLightOosVerdict, "OOS_TESTNET_LIGHT_NOT_EVALUATED"));
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "testnet_oos_blocker", FirstNonNone(candidate.TestnetLightOosBlocker, "NONE"));
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "mainnet_oos_requirement", "FULL_OOS_PASS_REQUIRED");
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "cycle_demoted", candidate.CycleDemoted.ToString().ToLowerInvariant());
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "cycle_demotion_reason", FirstNonNone(candidate.CycleDemotionReason, "NONE"));
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "rotation_target", FirstNonNone(candidate.NextOpportunityTarget, "NONE"));
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "oos_rotation_rank", candidate.OosRotationRank.ToString(System.Globalization.CultureInfo.InvariantCulture));
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "horizon_oos_stability", FormatRuntimeDecimal(candidate.HorizonOosStability, 4));
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "signal_decay_penalty", FormatRuntimeDecimal(candidate.SignalDecayPenalty, 4));
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "floor_gap_driver", FirstNonNone(candidate.FloorGapDriver, "UNKNOWN"));
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "fastest_clean_proof_path", FirstNonNone(candidate.FastestCleanProofPath, "WAIT_FOR_CLEAN_TESTNET_PROOF"));
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "auto_rearm", candidate.AutoRearmStatus);
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "auto_rearm_blocker", candidate.AutoRearmBlocker);
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "proof_slot_status", candidate.ProofSlotStatus);
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "slot_capacity", candidate.ProofSlotCapacityReason);
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "submit_exact_match", finalExecutable ? "PENDING_SUBMIT_GATE" : "NOT_EVALUATED_EARLIER_GATE");
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "policy_verdict", candidate.PolicyVerdict);
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "policy_allowed_candidates", candidate.PolicyAllowedCandidateCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "policy_blocked_candidates", candidate.PolicyBlockedCandidateCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "policy_demotion_applied", candidate.PolicyDemotionApplied.ToString().ToLowerInvariant());
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "policy_rotation_target", FirstNonNone(candidate.PolicyRotationTarget, "NONE"));
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "global_opportunity_candidates", candidate.GlobalOpportunityCandidateCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "legal_executable_candidates", candidate.LegalExecutableCandidateCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "opportunity_rotation_decision", FirstNonNone(candidate.OpportunityRotationDecision, "NONE"));
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "next_opportunity_target", FirstNonNone(candidate.NextOpportunityTarget, "NONE"));
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "best_opportunity_blocker", FirstNonNone(candidate.BestOpportunityBlocker, "NONE"));
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "best_opportunity_mtc", FormatRuntimeDecimal(candidate.BestOpportunityMtc, 4));
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "best_top2_mtc", FormatRuntimeDecimal(candidate.BestTop2Mtc, 4));
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "edge_factory_rank", candidate.EdgeFactoryRank.ToString(System.Globalization.CultureInfo.InvariantCulture));
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "edge_factory_candidates", candidate.EdgeFactoryCandidates.ToString(System.Globalization.CultureInfo.InvariantCulture));
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "edge_factory_rows", FirstNonNone(candidate.EdgeFactoryRows, "NONE"));
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "legal_candidate_race", FirstNonNone(candidate.LegalCandidateRace, "UNKNOWN"));
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "topn_horizon_count", candidate.TopNHorizonCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "selected_legal_horizon", FirstNonNone(candidate.SelectedLegalHorizon, "NONE"));
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "expected_move_bps", FormatRuntimeDecimal(candidate.ExpectedMoveBps, 4));
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "expected_net_bps", FormatRuntimeDecimal(candidate.ExpectedNetBps, 4));
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "mtc", FormatRuntimeDecimal(candidate.MoveToCostRatio, 4));
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "move_to_cost_ratio", FormatRuntimeDecimal(candidate.MoveToCostRatio, 4));
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "cost_gap_bps", FormatRuntimeDecimal(candidate.CostGapBps, 4));
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "maker_fill_probability", FormatRuntimeDecimal(candidate.MakerFillProbability, 4));
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "size_usdt", finalExecutable ? FormatRuntimeDecimal(candidate.ComputedSizeUsdt, 4) : "0");
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "qty", finalExecutable ? FormatRuntimeDecimal(candidate.Qty, 8) : "0");
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "computed_unit_verdict", candidate.ComputedUnitVerdict);
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "computed_unit_detail", CompactTruthToken(candidate.ComputedUnitDetail, 72));
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "computed_cost_ready", candidate.ComputedCostObjectReady.ToString().ToLowerInvariant());
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "cost_blocker", FirstNonNone(candidate.CostGrossBlocker, "NONE"));
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "cost_component", FirstNonNone(candidate.CostDominantComponent, "UNKNOWN"));
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "cost_source", FirstNonNone(candidate.CanonicalCostSource, "CANONICAL_COST_OBJECT"));
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "cost_scope_key", CompactTruthToken(FirstNonNone(candidate.CanonicalCostScopeKey, candidate.Key), 72));
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "scoped_cost_status", FirstNonNone(candidate.ScopedCostStatus, "SCOPED_COST_INCOMPLETE"));
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "missing_cost_fields", FirstNonNone(candidate.MissingCostFields, "NONE"));
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "scoped_entry_price", FormatRuntimeDecimal(candidate.ScopedEntryPrice, 8));
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "scoped_qty", FormatRuntimeDecimal(candidate.ScopedQty, 8));
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "scoped_size_usdt", FormatRuntimeDecimal(candidate.ScopedSizeUsdt, 4));
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "scoped_book_time_utc", FirstNonNone(candidate.ScopedBookTimeUtc, "NONE"));
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "cost_source_fresh", candidate.CostSourceFresh.ToString().ToLowerInvariant());
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "cost_gross", FormatRuntimeDecimal(candidate.CanonicalCostGross, 4));
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "max_cost_gross", FormatRuntimeDecimal(candidate.CanonicalMaxCostGross, 4));
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "filter_status", canonicalFilterStatus);
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "filter_source", FirstNonNone(candidate.SizingEvidenceSource, "NONE"));
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "book_status", canonicalBookStatus);
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "book_source", FirstNonNone(candidate.BookEvidenceSource, "NONE"));
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "top1_score", FormatRuntimeDecimal(candidate.Top1Score, 4));
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "top2_horizon", candidate.Top2Horizon);
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "top2_score", FormatRuntimeDecimal(candidate.Top2Score, 4));
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "promotion_decision", candidate.PromotionDecision);
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "promotion_blocker", candidate.PromotionBlocker);
            session.DecisionCardTruth = SetDecisionCardValue(session.DecisionCardTruth, "selected_horizon_reason", candidate.SelectedHorizonReason);
            session.ShadowLearningTruth = BuildShadowLearningTruthLine(session.DecisionCardTruth, blocker);
            session.CalibrationTruth = BuildCalibrationTruthLine(session.DecisionCardTruth);
            session.MicrostructureTruth = BuildMicrostructureTruthLine(session, session.DecisionCardTruth);
            session.MainnetSimulatorTruth = BuildMainnetSimulatorTruthLine(session.DecisionCardTruth);
            session.OutcomeLabTruth = BuildOutcomeLabTruthLine(session.DecisionCardTruth);
            session.CleanScoreboardTruth = BuildCleanScoreboardTruthLine(session.DecisionCardTruth);
            session.NoTradeCorrectnessTruth = BuildNoTradeCorrectnessTruthLine(session.DecisionCardTruth);
            session.BestMissedOpportunityTruth = BuildBestMissedOpportunityTruthLine(session.DecisionCardTruth);
            session.HeavyLoopTruth = BuildHeavyLoopTruthLine(session.DecisionCardTruth);

            string readback = SafeText(session.SurvivorProductReadbackBundle, string.Empty);
            string target = BuildTargetFromEdgeId(candidate.Key);
            readback = SetDelimitedValue(readback, ReadbackKeys.CanonicalExecutionCandidate, BuildCanonicalExecutionCandidateToken(candidate));
            readback = SetDelimitedValue(readback, ReadbackKeys.CanonicalExecutionKey, candidate.Key);
            readback = SetDelimitedValue(readback, ReadbackKeys.CanonicalExecutionMode, candidate.Mode);
            readback = SetDelimitedValue(readback, ReadbackKeys.CanonicalExecutionSymbol, candidate.Symbol);
            readback = SetDelimitedValue(readback, ReadbackKeys.CanonicalExecutionSide, candidate.Side);
            readback = SetDelimitedValue(readback, ReadbackKeys.CanonicalExecutionHorizon, candidate.Horizon);
            readback = SetDelimitedValue(readback, ReadbackKeys.CanonicalExecutionScore, FormatRuntimeDecimal(candidate.LegalProfitScore, 4));
            readback = SetDelimitedValue(readback, ReadbackKeys.CanonicalRepairScore, FormatRuntimeDecimal(candidate.RepairScore, 4));
            readback = SetDelimitedValue(readback, ReadbackKeys.CanonicalExecutionBlocker, blocker);
            readback = SetDelimitedValue(readback, ReadbackKeys.CanonicalExecutionBlockerDetail, candidate.BlockerDetail);
            readback = SetDelimitedValue(readback, ReadbackKeys.CanonicalRepairRoot, candidate.RepairRoot);
            readback = SetDelimitedValue(readback, ReadbackKeys.CanonicalRepairNextAction, candidate.RepairNextAction);
            readback = SetDelimitedValue(readback, ReadbackKeys.SideCourtVerdict, candidate.SideCourtVerdict);
            readback = SetDelimitedValue(readback, ReadbackKeys.SideCourtDemoted, candidate.SideCourtDemoted.ToString().ToLowerInvariant());
            readback = SetDelimitedValue(readback, ReadbackKeys.SideCourtDemoteReason, FirstNonNone(candidate.SideCourtDemotionReason, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.HotOos, candidate.HotOosEligible.ToString().ToLowerInvariant());
            readback = SetDelimitedValue(readback, ReadbackKeys.HotOosVerdict, FirstNonNone(candidate.HotOosVerdict, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.TestnetOosLane, candidate.TestnetLightOosEligible ? "LIGHT_ALLOWED" : "FULL_OOS_REQUIRED");
            readback = SetDelimitedValue(readback, ReadbackKeys.TestnetOosVerdict, FirstNonNone(candidate.TestnetLightOosVerdict, "OOS_TESTNET_LIGHT_NOT_EVALUATED"));
            readback = SetDelimitedValue(readback, ReadbackKeys.TestnetOosBlocker, FirstNonNone(candidate.TestnetLightOosBlocker, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.MainnetOosRequirement, "FULL_OOS_PASS_REQUIRED");
            readback = SetDelimitedValue(readback, ReadbackKeys.CycleDemoted, candidate.CycleDemoted.ToString().ToLowerInvariant());
            readback = SetDelimitedValue(readback, ReadbackKeys.CycleDemotionReason, FirstNonNone(candidate.CycleDemotionReason, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.RotationTarget, FirstNonNone(candidate.NextOpportunityTarget, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.OosRotationRank, candidate.OosRotationRank.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.HorizonOosStability, FormatRuntimeDecimal(candidate.HorizonOosStability, 4));
            readback = SetDelimitedValue(readback, ReadbackKeys.SignalDecayPenalty, FormatRuntimeDecimal(candidate.SignalDecayPenalty, 4));
            readback = SetDelimitedValue(readback, ReadbackKeys.FloorGapDriver, FirstNonNone(candidate.FloorGapDriver, "UNKNOWN"));
            readback = SetDelimitedValue(readback, ReadbackKeys.FastestCleanProofPath, FirstNonNone(candidate.FastestCleanProofPath, "WAIT_FOR_CLEAN_TESTNET_PROOF"));
            readback = SetDelimitedValue(readback, ReadbackKeys.AutoRearm, candidate.AutoRearmStatus);
            readback = SetDelimitedValue(readback, ReadbackKeys.AutoRearmBlocker, candidate.AutoRearmBlocker);
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofSlotStatus, candidate.ProofSlotStatus);
            readback = SetDelimitedValue(readback, ReadbackKeys.SlotCapacity, candidate.ProofSlotCapacityReason);
            readback = SetDelimitedValue(readback, ReadbackKeys.SubmitExactMatch, finalExecutable ? "PENDING_SUBMIT_GATE" : "NOT_EVALUATED_EARLIER_GATE");
            readback = SetDelimitedValue(readback, ReadbackKeys.CanonicalExecutionNextAction, finalNextAction);
            readback = SetDelimitedValue(readback, ReadbackKeys.CanonicalExecutionPolicyVerdict, candidate.PolicyVerdict);
            readback = SetDelimitedValue(readback, ReadbackKeys.PolicyAllowedCandidates, candidate.PolicyAllowedCandidateCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.PolicyBlockedCandidates, candidate.PolicyBlockedCandidateCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.PolicyDemotionApplied, candidate.PolicyDemotionApplied.ToString().ToLowerInvariant());
            readback = SetDelimitedValue(readback, ReadbackKeys.PolicyRotationTarget, FirstNonNone(candidate.PolicyRotationTarget, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.GlobalOpportunityCandidates, candidate.GlobalOpportunityCandidateCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.LegalExecutableCandidates, candidate.LegalExecutableCandidateCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.OpportunityRotationDecision, FirstNonNone(candidate.OpportunityRotationDecision, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.NextOpportunityTarget, FirstNonNone(candidate.NextOpportunityTarget, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.BestOpportunityBlocker, FirstNonNone(candidate.BestOpportunityBlocker, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.BestOpportunityMtc, FormatRuntimeDecimal(candidate.BestOpportunityMtc, 4));
            readback = SetDelimitedValue(readback, ReadbackKeys.BestTop2Mtc, FormatRuntimeDecimal(candidate.BestTop2Mtc, 4));
            readback = SetDelimitedValue(readback, ReadbackKeys.EdgeFactoryRank, candidate.EdgeFactoryRank.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.EdgeFactoryCandidates, candidate.EdgeFactoryCandidates.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.EdgeFactoryRows, FirstNonNone(candidate.EdgeFactoryRows, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.LegalCandidateRace, FirstNonNone(candidate.LegalCandidateRace, "UNKNOWN"));
            readback = SetDelimitedValue(readback, ReadbackKeys.TopnHorizonCount, candidate.TopNHorizonCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.SelectedLegalHorizon, FirstNonNone(candidate.SelectedLegalHorizon, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.CanonicalComputedUnitVerdict, candidate.ComputedUnitVerdict);
            readback = SetDelimitedValue(readback, ReadbackKeys.CanonicalComputedUnitDetail, CompactTruthToken(candidate.ComputedUnitDetail, 72));
            readback = SetDelimitedValue(readback, ReadbackKeys.CanonicalComputedCostReady, candidate.ComputedCostObjectReady.ToString().ToLowerInvariant());
            readback = SetDelimitedValue(readback, ReadbackKeys.CanonicalComputedComponentMatch, candidate.ComputedComponentMatch.ToString().ToLowerInvariant());
            readback = SetDelimitedValue(readback, ReadbackKeys.CostBlocker, FirstNonNone(candidate.CostGrossBlocker, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.CostComponent, FirstNonNone(candidate.CostDominantComponent, "UNKNOWN"));
            readback = SetDelimitedValue(readback, ReadbackKeys.CostSource, FirstNonNone(candidate.CanonicalCostSource, "CANONICAL_COST_OBJECT"));
            readback = SetDelimitedValue(readback, ReadbackKeys.CostScopeKey, CompactTruthToken(FirstNonNone(candidate.CanonicalCostScopeKey, candidate.Key), 72));
            readback = SetDelimitedValue(readback, ReadbackKeys.ScopedCostStatus, FirstNonNone(candidate.ScopedCostStatus, "SCOPED_COST_INCOMPLETE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.MissingCostFields, FirstNonNone(candidate.MissingCostFields, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.ScopedEntryPrice, FormatRuntimeDecimal(candidate.ScopedEntryPrice, 8));
            readback = SetDelimitedValue(readback, ReadbackKeys.ScopedQty, FormatRuntimeDecimal(candidate.ScopedQty, 8));
            readback = SetDelimitedValue(readback, ReadbackKeys.ScopedSizeUsdt, FormatRuntimeDecimal(candidate.ScopedSizeUsdt, 4));
            readback = SetDelimitedValue(readback, ReadbackKeys.ScopedBookTimeUtc, FirstNonNone(candidate.ScopedBookTimeUtc, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.CostSourceFresh, candidate.CostSourceFresh.ToString().ToLowerInvariant());
            readback = SetDelimitedValue(readback, ReadbackKeys.CostGross, FormatRuntimeDecimal(candidate.CanonicalCostGross, 4));
            readback = SetDelimitedValue(readback, ReadbackKeys.MaxCostGross, FormatRuntimeDecimal(candidate.CanonicalMaxCostGross, 4));
            readback = SetDelimitedValue(readback, ReadbackKeys.CanonicalComputedSizeUsdt, FormatRuntimeDecimal(candidate.ComputedSizeUsdt, 4));
            readback = SetDelimitedValue(readback, ReadbackKeys.CanonicalComputedQty, FormatRuntimeDecimal(candidate.ComputedQty, 8));
            readback = SetDelimitedValue(readback, ReadbackKeys.CanonicalFilterStatus, canonicalFilterStatus);
            readback = SetDelimitedValue(readback, ReadbackKeys.CanonicalSizingSource, FirstNonNone(candidate.SizingEvidenceSource, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.CanonicalBookStatus, canonicalBookStatus);
            readback = SetDelimitedValue(readback, ReadbackKeys.CanonicalBookSource, FirstNonNone(candidate.BookEvidenceSource, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.CanonicalTop1Score, FormatRuntimeDecimal(candidate.Top1Score, 4));
            readback = SetDelimitedValue(readback, ReadbackKeys.CanonicalTop2Horizon, FirstNonNone(candidate.Top2Horizon, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.CanonicalTop2Score, FormatRuntimeDecimal(candidate.Top2Score, 4));
            readback = SetDelimitedValue(readback, ReadbackKeys.CanonicalPromotionDecision, FirstNonNone(candidate.PromotionDecision, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.CanonicalPromotionBlocker, FirstNonNone(candidate.PromotionBlocker, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.CanonicalPromotionOosAction, promotionOosAction);
            readback = SetDelimitedValue(readback, ReadbackKeys.CanonicalPromotionDemotionOrRescue, promotionDemotionOrRescue);
            readback = SetDelimitedValue(readback, ReadbackKeys.CanonicalSelectedHorizonReason, FirstNonNone(candidate.SelectedHorizonReason, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.Target, target);
            readback = SetDelimitedValue(readback, ReadbackKeys.Symbol, candidate.Symbol);
            readback = SetDelimitedValue(readback, ReadbackKeys.BestExecutionSymbol, candidate.Symbol);
            readback = SetDelimitedValue(readback, ReadbackKeys.BestStableSide, candidate.Side);
            readback = SetDelimitedValue(readback, ReadbackKeys.BestStableHorizon, candidate.Horizon);
            readback = SetDelimitedValue(readback, ReadbackKeys.DecisionCardTruth, session.DecisionCardTruth);
            readback = SetDelimitedValue(readback, ReadbackKeys.FullyLoadedNet, candidate.ExpectedNetBps.ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.MoveToCostRatio, candidate.MoveToCostRatio.ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.MoveToCostRequired, MinFullyLoadedMoveToCostRatio.ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.MakerFillProbability, candidate.MakerFillProbability.ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ExpectedNetBpsPerHour, candidate.ExpectedNetBpsPerHour.ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
            if (candidate.Bid > 0m && candidate.Ask > 0m && candidate.Bid < candidate.Ask)
            {
                readback = SetDelimitedValue(readback, ReadbackKeys.BookBidPrice, candidate.Bid.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.BookAskPrice, candidate.Ask.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
            }
            if (candidate.EntryLimitPrice > 0m)
                readback = SetDelimitedValue(readback, ReadbackKeys.EntryLimitPrice, candidate.EntryLimitPrice.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
            if (candidate.EntryReferencePrice > 0m)
                readback = SetDelimitedValue(readback, ReadbackKeys.EntryReferencePrice, candidate.EntryReferencePrice.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
            if (finalExecutable)
            {
                session.ExactBlocker = "NONE";
                session.ExactNextAction = "RUN_FAST_MAKER_TESTNET_PILOT";
                session.PermanentAutonomyNextAction = session.ExactNextAction;
                session.ParallelProofBlocker = "NONE";
                session.SafeRearmVerdict = "AUTO_TESTNET_REARM_ALLOWED";
                session.SafeRearmBlocker = string.Empty;
                session.SafeProofReadinessVerdict = "AUTO_TESTNET_REARM_READY";
                session.SafeProofGateBundle = "one_shot=AUTO_REARM|budget=1|auto_repeat=true|testnet_only=true|mainnet=FORBIDDEN|short_mainnet=FORBIDDEN|source=validation_freshness_contract";
                session.NextMeasuredOutcomePolicy = "allowed=AUTO_TESTNET_MAKER_PROOF_ONLY|mainnet=FORBIDDEN";
                readback = SetDelimitedValue(readback, ReadbackKeys.TargetClass, "Fast Maker Pilot");
                readback = SetDelimitedValue(readback, ReadbackKeys.TestnetState, "FAST_MAKER_PILOT_READY");
                readback = SetDelimitedValue(readback, ReadbackKeys.PublicBlocker, "NONE");
                readback = SetDelimitedValue(readback, ReadbackKeys.RawBlocker, "NONE");
                readback = SetDelimitedValue(readback, ReadbackKeys.PublicNextAction, "RUN_FAST_MAKER_TESTNET_PILOT");
                readback = SetDelimitedValue(readback, ReadbackKeys.PermanentAutonomyNextAction, "RUN_FAST_MAKER_TESTNET_PILOT");
                readback = SetDelimitedValue(readback, ReadbackKeys.TargetNextAction, "RUN_FAST_MAKER_TESTNET_PILOT");
                readback = SetDelimitedValue(readback, ReadbackKeys.FastMakerPrecheckState, "FAST_MAKER_PRECHECK_PASS");
                readback = SetDelimitedValue(readback, ReadbackKeys.FastMakerPrecheckBlocker, "NONE");
                readback = SetDelimitedValue(readback, ReadbackKeys.ParallelPilotTargets, candidate.Key);
                readback = SetDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTopTestnetEdge, candidate.Key);
            }
            else
            {
                session.ExactBlocker = SafeText(candidate.Blocker, "NO_LEGAL_TESTNET_PROOF_SLOT");
                session.ExactNextAction = SafeText(candidate.NextAction, "ROTATE_TO_NEXT_LEGAL_MAKER_SLOT");
                session.PermanentAutonomyNextAction = session.ExactNextAction;
                session.ParallelProofBlocker = session.ExactBlocker;
                readback = SetDelimitedValue(readback, ReadbackKeys.TargetClass, "Candidate");
                readback = SetDelimitedValue(readback, ReadbackKeys.TestnetState, "NO_EXECUTABLE_TESTNET_EDGE");
                readback = SetDelimitedValue(readback, ReadbackKeys.PublicBlocker, session.ExactBlocker);
                readback = SetDelimitedValue(readback, ReadbackKeys.RawBlocker, session.ExactBlocker);
                readback = SetDelimitedValue(readback, ReadbackKeys.PublicNextAction, session.ExactNextAction);
                readback = SetDelimitedValue(readback, ReadbackKeys.PermanentAutonomyNextAction, session.ExactNextAction);
                readback = SetDelimitedValue(readback, ReadbackKeys.TargetNextAction, session.ExactNextAction);
                readback = SetDelimitedValue(readback, ReadbackKeys.FastMakerPrecheckState, "FAST_MAKER_PRECHECK_BLOCKED");
                readback = SetDelimitedValue(readback, ReadbackKeys.FastMakerPrecheckBlocker, session.ExactBlocker);
                readback = SetDelimitedValue(readback, ReadbackKeys.ParallelPilotTargets, candidate.Key);
                readback = SetDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTopTestnetEdge, "NONE");
                readback = SetDelimitedValue(readback, ReadbackKeys.ReadyTestnetEdgeCount, "0");
                readback = SetDelimitedValue(readback, ReadbackKeys.TestnetEdgeCount, "0");
            }
            session.SurvivorProductReadbackBundle = readback;
        }

        private static string BuildCanonicalExecutionCandidateToken(CanonicalExecutionCandidate candidate)
        {
            if (candidate == null || !candidate.HasCandidate)
                return "NONE";
            return SafeRuntimeToken(CompactTruthToken(candidate.Key, 64))
                + "|mode=" + SafeRuntimeToken(candidate.Mode)
                + "|score=" + FormatRuntimeDecimal(candidate.LegalProfitScore, 4)
                + "|repair_score=" + FormatRuntimeDecimal(candidate.RepairScore, 4)
                + "|net_bps=" + FormatRuntimeDecimal(candidate.ExpectedNetBps, 4)
                + "|net_per_hour=" + FormatRuntimeDecimal(candidate.ExpectedNetBpsPerHour, 4)
                + "|mtc=" + FormatRuntimeDecimal(candidate.MoveToCostRatio, 4)
                + "|cost_gap_bps=" + FormatRuntimeDecimal(candidate.CostGapBps, 4)
                + "|maker_fill=" + FormatRuntimeDecimal(candidate.MakerFillProbability, 4)
                + "|confidence=" + FormatRuntimeDecimal(candidate.Confidence, 4)
                + "|computed_unit_verdict=" + SafeRuntimeToken(candidate.ComputedUnitVerdict)
                + "|computed_unit_detail=" + SafeRuntimeToken(CompactTruthToken(candidate.ComputedUnitDetail, 54))
                + "|computed_cost_ready=" + candidate.ComputedCostObjectReady.ToString().ToLowerInvariant()
                + "|computed_component_match=" + candidate.ComputedComponentMatch.ToString().ToLowerInvariant()
                + "|computed_size_usdt=" + FormatRuntimeDecimal(candidate.ComputedSizeUsdt, 4)
                + "|computed_qty=" + FormatRuntimeDecimal(candidate.ComputedQty, 8)
                + "|computed_total_cost_bps=" + FormatRuntimeDecimal(candidate.ComputedTotalCostBps, 4)
                + "|filter_status=" + SafeRuntimeToken(BuildCanonicalFilterStatus(candidate))
                + "|filter_source=" + SafeRuntimeToken(candidate.SizingEvidenceSource)
                + "|book_status=" + SafeRuntimeToken(BuildCanonicalBookStatus(candidate))
                + "|book_source=" + SafeRuntimeToken(candidate.BookEvidenceSource)
                + "|top1_score=" + FormatRuntimeDecimal(candidate.Top1Score, 4)
                + "|top2_horizon=" + SafeRuntimeToken(candidate.Top2Horizon)
                + "|top2_score=" + FormatRuntimeDecimal(candidate.Top2Score, 4)
                + "|promotion_decision=" + SafeRuntimeToken(candidate.PromotionDecision)
                + "|promotion_blocker=" + SafeRuntimeToken(candidate.PromotionBlocker)
                + "|selected_horizon_reason=" + SafeRuntimeToken(candidate.SelectedHorizonReason)
                + "|policy=" + SafeRuntimeToken(candidate.PolicyVerdict)
                + "|policy_allowed_candidates=" + candidate.PolicyAllowedCandidateCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|policy_blocked_candidates=" + candidate.PolicyBlockedCandidateCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|policy_demotion_applied=" + candidate.PolicyDemotionApplied.ToString().ToLowerInvariant()
                + "|policy_rotation_target=" + SafeRuntimeToken(FirstNonNone(candidate.PolicyRotationTarget, "NONE"))
                + "|global_opportunity_candidates=" + candidate.GlobalOpportunityCandidateCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|legal_executable_candidates=" + candidate.LegalExecutableCandidateCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|opportunity_rotation_decision=" + SafeRuntimeToken(FirstNonNone(candidate.OpportunityRotationDecision, "NONE"))
                + "|next_opportunity_target=" + SafeRuntimeToken(FirstNonNone(candidate.NextOpportunityTarget, "NONE"))
                + "|best_opportunity_blocker=" + SafeRuntimeToken(FirstNonNone(candidate.BestOpportunityBlocker, "NONE"))
                + "|best_opportunity_mtc=" + FormatRuntimeDecimal(candidate.BestOpportunityMtc, 4)
                + "|best_top2_mtc=" + FormatRuntimeDecimal(candidate.BestTop2Mtc, 4)
                + "|edge_factory_rank=" + candidate.EdgeFactoryRank.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|edge_factory_candidates=" + candidate.EdgeFactoryCandidates.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|edge_factory_rows=" + SafeRuntimeToken(CompactTruthToken(FirstNonNone(candidate.EdgeFactoryRows, "NONE"), 360))
                + "|legal_candidate_race=" + SafeRuntimeToken(FirstNonNone(candidate.LegalCandidateRace, "UNKNOWN"))
                + "|topn_horizon_count=" + candidate.TopNHorizonCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|selected_legal_horizon=" + SafeRuntimeToken(FirstNonNone(candidate.SelectedLegalHorizon, "NONE"))
                + "|blocker=" + SafeRuntimeToken(candidate.Blocker)
                + "|detail=" + SafeRuntimeToken(candidate.BlockerDetail)
                + "|repair_lane=" + SafeRuntimeToken(candidate.RepairLane)
                + "|repair_root=" + SafeRuntimeToken(candidate.RepairRoot)
                + "|repair_next_action=" + SafeRuntimeToken(candidate.RepairNextAction)
                + "|side_court_verdict=" + SafeRuntimeToken(candidate.SideCourtVerdict)
                + "|side_court_demoted=" + candidate.SideCourtDemoted.ToString().ToLowerInvariant()
                + "|side_court_demote_reason=" + SafeRuntimeToken(FirstNonNone(candidate.SideCourtDemotionReason, "NONE"))
                + "|hot_oos=" + candidate.HotOosEligible.ToString().ToLowerInvariant()
                + "|hot_oos_verdict=" + SafeRuntimeToken(FirstNonNone(candidate.HotOosVerdict, "NONE"))
                + "|testnet_oos_lane=" + SafeRuntimeToken(candidate.TestnetLightOosEligible ? "LIGHT_ALLOWED" : "FULL_OOS_REQUIRED")
                + "|testnet_oos_verdict=" + SafeRuntimeToken(FirstNonNone(candidate.TestnetLightOosVerdict, "OOS_TESTNET_LIGHT_NOT_EVALUATED"))
                + "|testnet_oos_blocker=" + SafeRuntimeToken(FirstNonNone(candidate.TestnetLightOosBlocker, "NONE"))
                + "|mainnet_oos_requirement=FULL_OOS_PASS_REQUIRED"
                + "|cycle_demoted=" + candidate.CycleDemoted.ToString().ToLowerInvariant()
                + "|cycle_demotion_reason=" + SafeRuntimeToken(FirstNonNone(candidate.CycleDemotionReason, "NONE"))
                + "|oos_rotation_rank=" + candidate.OosRotationRank.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|horizon_oos_stability=" + FormatRuntimeDecimal(candidate.HorizonOosStability, 4)
                + "|signal_decay_penalty=" + FormatRuntimeDecimal(candidate.SignalDecayPenalty, 4)
                + "|floor_gap_driver=" + SafeRuntimeToken(FirstNonNone(candidate.FloorGapDriver, "UNKNOWN"))
                + "|fastest_clean_proof_path=" + SafeRuntimeToken(FirstNonNone(candidate.FastestCleanProofPath, "WAIT_FOR_CLEAN_TESTNET_PROOF"))
                + "|book_ready=" + candidate.BookReady.ToString().ToLowerInvariant()
                + "|data_ready=" + candidate.DataReady.ToString().ToLowerInvariant()
                + "|executable=" + candidate.IsExecutable.ToString().ToLowerInvariant()
                + "|next_action=" + SafeRuntimeToken(candidate.NextAction);
        }

        private static string ResolveCanonicalFinalBlocker(ExecutionSessionState session, CanonicalExecutionCandidate candidate)
        {
            string candidateBlocker = FirstNonNone(candidate == null ? null : candidate.Blocker, "NO_LEGAL_TESTNET_PROOF_SLOT");
            if (candidate != null && candidate.HasCandidate && !IsPolicyAllowedCanonicalCandidate(candidate))
            {
                string policyBlocker = BuildCanonicalExecutionCandidateBlocker(candidate, null);
                if (!string.Equals(policyBlocker, "NONE", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(policyBlocker, "NO_LEGAL_TESTNET_PROOF_SLOT", StringComparison.OrdinalIgnoreCase))
                    return policyBlocker;
            }
            candidateBlocker = RefineNoCostEligibleBlockerFromForensic(session, candidateBlocker);
            if (IsCanonicalNoTargetBlocker(candidateBlocker))
                return candidateBlocker;
            if (candidate != null
                && candidate.HasCandidate
                && candidate.LegalExecutableCandidateCount <= 0
                && IsCanonicalNoTargetBlocker(candidate.BestOpportunityBlocker)
                && IsCanonicalTerminalOpportunityRotation(candidate.OpportunityRotationDecision))
                return candidate.BestOpportunityBlocker;
            string projectedNoTarget = ResolveProjectedNoTargetBlocker(session);
            projectedNoTarget = RefineNoCostEligibleBlockerFromForensic(session, projectedNoTarget);
            if (IsCanonicalNoTargetBlocker(projectedNoTarget))
                return projectedNoTarget;
            if (candidate != null
                && candidate.HasCandidate
                && candidate.LegalExecutableCandidateCount <= 0
                && IsCanonicalCycleDemoted(candidate)
                && IsCanonicalNoTargetBlocker(candidate.BestOpportunityBlocker))
                return candidate.BestOpportunityBlocker;
            if (candidate != null && candidate.HasCandidate
                && !string.Equals(FirstNonNone(candidate.PromotionBlocker, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase))
                return candidate.PromotionBlocker;
            string readback = SafeText(session == null ? null : session.SurvivorProductReadbackBundle, string.Empty);
            string sessionBlocker = FirstNonNone(
                session == null ? null : session.ExactBlocker,
                ExtractDelimitedValue(readback, ReadbackKeys.PublicBlocker),
                "NONE");
            sessionBlocker = RefineNoCostEligibleBlockerFromForensic(session, sessionBlocker);
            bool isCandidateReadyOrTransientBlocked = false;
            if (candidate != null && candidate.HasCandidate)
            {
                string cb = FirstNonNone(candidate.Blocker, "NONE");
                if (string.Equals(cb, "NONE", StringComparison.OrdinalIgnoreCase)
                    || IsTransientPrecheckOrCostBlocker(cb))
                {
                    isCandidateReadyOrTransientBlocked = true;
                }
            }

            if (candidate != null
                && (candidate.IsExecutable || isCandidateReadyOrTransientBlocked)
                && (string.Equals(sessionBlocker, "NO_LEGAL_TESTNET_PROOF_SLOT", StringComparison.OrdinalIgnoreCase)
                    || IsTransientPrecheckOrCostBlocker(sessionBlocker)))
                return candidateBlocker;
            if (IsDominantCanonicalFinalBlocker(sessionBlocker)
                && (IsPublishedCanonicalCandidate(session, candidate) || IsPolicyOrRuntimeFinalBlocker(sessionBlocker)))
                return sessionBlocker;
            return candidateBlocker;
        }

        // ------------------------------------------------------------------------------------------------
        // gathered from OosFinalizerRuntime
        // ------------------------------------------------------------------------------------------------

        private static int CountCsvTokens(string current)
        {
            string safeCurrent = SafeText(current, "NONE").Trim();
            if (string.Equals(safeCurrent, "NONE", StringComparison.OrdinalIgnoreCase) || safeCurrent.Length == 0)
                return 0;
            string[] parts = safeCurrent.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            int count = 0;
            for (int i = 0; i < parts.Length; i++)
            {
                if (!string.IsNullOrWhiteSpace(parts[i]) && !string.Equals(parts[i].Trim(), "NONE", StringComparison.OrdinalIgnoreCase))
                    count++;
            }
            return count;
        }
    }
}
